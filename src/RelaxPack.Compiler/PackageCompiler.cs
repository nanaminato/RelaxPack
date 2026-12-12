using System.Diagnostics;
using System.IO.Compression;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using RelaxPack.Core;

namespace RelaxPack.Compiler;

public sealed record PlannedFile(string Source, string Destination, string? Component = null);
public sealed record InspectedPackage(string Path, long Bytes, string Sha256, bool HasCertificateTable, Manifest Manifest,
    string EngineArchitecture = "unknown");

public sealed class PackageDigestMismatchException(string expected, string actual)
    : IOException($"Installer SHA-256 mismatch. Expected {expected}, received {actual}.")
{
    public string Expected { get; } = expected;
    public string Actual { get; } = actual;
}

public static class PackageCompiler
{
    public static InspectedPackage Inspect(string path) => Inspect(path, null);

    public static InspectedPackage Inspect(string path, string? expectedSha256)
    {
        path = Path.GetFullPath(path);
        Paths.NoLinks(path);
        using var input = File.OpenRead(path);
        string? digest = null;
        if (expectedSha256 is not null)
        {
            if (expectedSha256.Length != 64 || !expectedSha256.All(Uri.IsHexDigit))
                throw new ArgumentException("Expected SHA-256 must contain exactly 64 hexadecimal digits.", nameof(expectedSha256));
            digest = Convert.ToHexStringLower(SHA256.HashData(input));
            if (!digest.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new PackageDigestMismatchException(expectedSha256, digest);
        }
        bool hasCertificateTable = Bundle.GetPayloadEnd(input, out Machine machine) < input.Length;
        string architecture = machine switch
        {
            Machine.Amd64 => "x64",
            Machine.Arm64 => "arm64",
            Machine.I386 => "x86",
            _ => "unknown"
        };
        using var archive = Bundle.Open(input);
        var manifest = Bundle.ReadManifest(archive);
        var buffer = new byte[128 * 1024];
        Bundle.ReadFiles(archive, manifest.Format, manifest.Files, (file, contents) =>
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long remaining = file.Bytes;
            while (remaining > 0)
            {
                int count = Bundle.ReadPayload(contents, buffer.AsSpan(0, (int)Math.Min(remaining, buffer.Length)));
                if (count == 0)
                    break;
                hash.AppendData(buffer, 0, count);
                remaining -= count;
            }
            if (remaining != 0
                || !Convert.ToHexStringLower(hash.GetHashAndReset()).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Payload verification failed: {file.Path}");
        }, (_, _) => { }); // Each reused file has the length and digest of its verified owner.
        input.Position = 0;
        return new InspectedPackage(path, input.Length, digest ?? Convert.ToHexStringLower(SHA256.HashData(input)),
            hasCertificateTable, manifest, architecture);
    }

    public static Project Load(string path)
    {
        using var input = File.OpenRead(path);
        return Load(input);
    }

    public static Project Load(Stream input)
    {
        var project = JsonSerializer.Deserialize(input, PackJson.Default.Project)
            ?? throw new InvalidDataException("Project JSON must contain an object.");
        project.Validate();
        return project;
    }

    public static PlannedFile[] Plan(Project project, string projectPath)
    {
        project.Validate();
        string projectDirectory = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var files = new SortedDictionary<string, PlannedFile>(StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int sourceIndex = 0; sourceIndex < project.Sources.Length; sourceIndex++)
        {
            var source = project.Sources[sourceIndex];
            string sourcePath = $"$.sources[{sourceIndex}]";
            string root = Path.GetFullPath(source.Directory, projectDirectory);
            FileAttributes sourceAttributes;
            try { sourceAttributes = File.GetAttributes(root); }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                throw ProjectValidation.Error(sourcePath + ".directory",
                    $"Source directory does not exist: {root}. Update the path or publish the application before packaging.");
            }
            if (!sourceAttributes.HasFlag(FileAttributes.Directory))
                throw ProjectValidation.Error(sourcePath + ".directory",
                    $"Source path is a file: {root}. Specify the directory containing the files to package.");
            var include = (source.Include ?? []).Select(CompileGlob).ToArray();
            var exclude = (source.Exclude ?? []).Select(CompileGlob).ToArray();
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.TryPop(out string? directory))
            {
                Paths.NoLinks(directory);
                foreach (var item in Directory.EnumerateFileSystemEntries(directory))
                {
                    Paths.NoLinks(item);
                    if (Directory.Exists(item))
                    {
                        pending.Push(item);
                        continue;
                    }

                    string relative = Path.GetRelativePath(root, item).Replace('\\', '/');
                    if ((include.Length != 0 && !include.Any(glob => glob.IsMatch(relative)))
                        || exclude.Any(glob => glob.IsMatch(relative)))
                        continue;
                    string destination = source.Destination.Length == 0 ? relative : $"{source.Destination}/{relative}";
                    try { Paths.ValidatePayloadPath(destination); }
                    catch (InvalidDataException error)
                    {
                        throw ProjectValidation.Error(sourcePath, $"{error.Message} Change the destination or exclude this file from the source.");
                    }
                    if (!files.TryAdd(destination, new PlannedFile(item, destination, source.Component)) || directories.Contains(destination))
                        throw ProjectValidation.Error(sourcePath, $"Conflicting destination: {destination}. Use a different destination or exclude the overlapping file.");
                    for (int index = destination.IndexOf('/'); index >= 0; index = destination.IndexOf('/', index + 1))
                    {
                        string parent = destination[..index];
                        if (files.ContainsKey(parent))
                            throw ProjectValidation.Error(sourcePath, $"Destination is both a file and a directory: {parent}. Change the destination or exclude the overlapping file.");
                        if (directories.TryGetValue(parent, out string? existingParent) && existingParent != parent)
                            throw ProjectValidation.Error(sourcePath,
                                $"Directory destinations differ only by case: {existingParent} and {parent}. Use identical casing in every source mapping.");
                        directories.Add(parent);
                    }
                }
            }
        }
        if (files.Count == 0)
            throw ProjectValidation.Error("$.sources", "No files matched. Check source directories and filters.");
        if (!files.Values.Any(file => file.Component is null))
            throw ProjectValidation.Error("$.sources", "At least one file must be assigned to the base installation. Leave component unset for a source containing required files.");
        if (project.LaunchAfterInstall is { } launch && (!files.TryGetValue(launch, out var launchFile)
            || launchFile.Component is not null || launchFile.Destination != launch))
            throw ProjectValidation.Error("$.launchAfterInstall", "Launch target must match a required base file destination, including its casing.");
        if (project.InstalledAppIcon is { } icon && (!files.TryGetValue(icon, out var iconFile)
            || iconFile.Component is not null || iconFile.Destination != icon))
            throw ProjectValidation.Error("$.installedAppIcon", "$.installedAppIcon must match a required base file destination, including its casing.");
        var shortcuts = project.Shortcuts ?? [];
        for (int index = 0; index < shortcuts.Length; index++)
        {
            var shortcut = shortcuts[index];
            if (!files.ContainsKey(shortcut.Target))
                throw ProjectValidation.Error($"$.shortcuts[{index}].target",
                    $"Shortcut target is missing from the package: {shortcut.Target}. Use a packaged executable destination.");
        }
        var actions = project.Actions ?? [];
        for (int index = 0; index < actions.Length; index++)
        {
            var action = actions[index];
            if (!files.TryGetValue(action.Executable, out var executable) || executable.Component is not null)
                throw ProjectValidation.Error($"$.actions[{index}].executable",
                    $"Action executable must be in the required base files: {action.Executable}. Check the file mapping and its component.");
        }
        var services = project.Services ?? [];
        for (int index = 0; index < services.Length; index++)
        {
            var service = services[index];
            if (!files.TryGetValue(service.Executable, out var serviceFile) || serviceFile.Component is not null)
                throw ProjectValidation.Error($"$.services[{index}].executable",
                    $"Service executable must be in the required base files: {service.Executable}. Check the file mapping and its component.");
        }
        var drivers = project.Drivers ?? [];
        for (int index = 0; index < drivers.Length; index++)
        {
            var driver = drivers[index];
            int separator = driver.Inf.LastIndexOf('/');
            if (separator < 0)
                throw ProjectValidation.Error($"$.drivers[{index}].inf", "Place each driver package in a dedicated payload subdirectory.");
            string directory = driver.Inf[..(separator + 1)];
            var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, field) in driver.PayloadPaths(index))
            {
                if (!files.TryGetValue(path, out var driverFile)
                    || !string.Equals(driverFile.Component, driver.Component, StringComparison.OrdinalIgnoreCase))
                    throw ProjectValidation.Error(field, $"Driver file must be mapped to the same component as its declaration: {path}.");
                expected.Add(path);
            }
            string? extra = files.Keys.FirstOrDefault(path =>
                path.StartsWith(directory, StringComparison.OrdinalIgnoreCase) && !expected.Contains(path));
            if (extra is not null)
                throw ProjectValidation.Error($"$.drivers[{index}].inf", $"Move the undeclared file out of the driver directory: {extra}.");
        }
        return files.Values.ToArray();
    }

    private static Regex CompileGlob(string glob)
    {
        string pattern = Regex.Escape(glob).Replace(@"\*\*/", "(?:.*/)?")
            .Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
        return new Regex($@"\A{pattern}\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    }

    public static string[] Compile(Project project, string projectPath, string enginePath, string outputPath,
        AuthenticodeOptions? signing = null) => CompileWithArtifacts(project, projectPath, enginePath, outputPath, signing)
        .Select(artifact => artifact.Path).ToArray();

    public static BuildArtifact[] CompileWithArtifacts(Project project, string projectPath, string enginePath, string outputPath,
        AuthenticodeOptions? signing = null, bool driverValidationOnly = false, bool driverStoreDeployment = false,
        bool driverDeviceDeployment = false)
    {
        var plan = Plan(project, projectPath);
        if ((project.Drivers is { Length: > 0 }) != (driverValidationOnly || driverStoreDeployment || driverDeviceDeployment)
            || (driverValidationOnly && (driverStoreDeployment || driverDeviceDeployment))
            || (driverStoreDeployment && driverDeviceDeployment))
            throw ProjectValidation.Error("$.drivers", "Driver projects require one explicit validation, store or device deployment option.");
        driverStoreDeployment |= driverDeviceDeployment;
        if (driverValidationOnly || driverStoreDeployment)
        {
            Paths.NoLinks(enginePath);
            var version = FileVersionInfo.GetVersionInfo(enginePath);
            var required = driverDeviceDeployment ? new Version(0, 1, 8)
                : driverStoreDeployment ? new Version(0, 1, 7) : new Version(0, 1, 3);
            if (version.ProductName != "RelaxPack.Bootstrapper" ||
                new Version(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart) < required)
                throw ProjectValidation.Error("$.drivers", $"A driver package requires RelaxPack Bootstrapper {required} or later.");
            if (driverStoreDeployment && project.Drivers!.Any(driver => driver.Mode != "store") != driverDeviceDeployment)
                throw ProjectValidation.Error("$.drivers", "Choose store deployment for store drivers or device deployment for PnP and ROOT drivers.");
            if (project.PortableZip)
                throw ProjectValidation.Error("$.portableZip", "Driver packages require Setup and cannot be published as a portable ZIP.");
            if (driverValidationOnly && project.RegisterInstalledApp)
                throw ProjectValidation.Error("$.registerInstalledApp", "A driver validation package cannot register an installed application.");
            using var image = File.OpenRead(enginePath);
            Bundle.GetPayloadEnd(image, out Machine machine);
            string? architecture = machine switch { Machine.Amd64 => "x64", Machine.Arm64 => "arm64", _ => null };
            if (project.Drivers!.Any(driver => driver.Architecture != architecture))
                throw ProjectValidation.Error("$.drivers", "Each driver must match the bootstrapper architecture.");
        }
        int format = project.Compression switch
        {
            "solidBrotliMax" => Bundle.OptimizedSolidFormat,
            "solidBrotliDedup" => Bundle.DeduplicatedSolidFormat,
            "solidBrotli" => Bundle.SolidFormat,
            _ => 1
        };
        var compression = project.Compression switch
        {
            "fastest" => CompressionLevel.Fastest,
            "smallestSize" => CompressionLevel.SmallestSize,
            "none" => CompressionLevel.NoCompression,
            _ => CompressionLevel.Optimal
        };
        enginePath = Path.GetFullPath(enginePath);
        outputPath = Path.GetFullPath(outputPath);
        Paths.NoLinks(enginePath);
        Paths.NoLinks(outputPath);
        if (Directory.Exists(outputPath) || File.Exists(outputPath))
            throw new IOException("Output directory already exists. Choose a new directory.");
        foreach (var source in project.Sources)
        {
            string sourceRoot = Path.GetFullPath(source.Directory, Path.GetDirectoryName(Path.GetFullPath(projectPath))!);
            string relative = Path.GetRelativePath(sourceRoot, outputPath);
            if (relative == "." || (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
                throw new IOException("Output directory must be outside each source directory.");
        }

        string staging = outputPath + ".tmp-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staging);
        try
        {
            string baseName = $"{project.Product.Id}-{project.Product.Version}";
            string installer = baseName + (driverValidationOnly ? "-DriverValidation.exe" : "-Setup.exe");
            string portable = baseName + "-portable.zip";
            string setupPath = Path.Combine(staging, installer);
            using (var engine = File.OpenRead(enginePath))
            using (var output = new FileStream(setupPath, FileMode.CreateNew))
            {
                if (Bundle.GetPayloadEnd(engine) != engine.Length)
                    throw new InvalidDataException("Use an unsigned bootstrapper. Sign the complete setup after bundling.");
                engine.Position = 0;
                engine.CopyTo(output);
            }
            var registry = project.Registry ?? [];
            var requiredEngine = registry.Any(entry => entry.ExpandString) ? (Type: "REG_EXPAND_SZ", Version: new Version(0, 1, 2))
                : registry.Any(entry => entry.Qword) ? (Type: "REG_QWORD", Version: new Version(0, 1, 1))
                : default;
            if (format == Bundle.OptimizedSolidFormat)
                requiredEngine = (Type: "Optimized solid Brotli", Version: new Version(0, 1, 11));
            else if (format == Bundle.DeduplicatedSolidFormat)
                requiredEngine = (Type: "Deduplicated solid Brotli", Version: new Version(0, 1, 10));
            else if (format == Bundle.SolidFormat)
                requiredEngine = (Type: "Solid Brotli", Version: new Version(0, 1, 9));
            string requiredField = format == 1 ? "$.registry" : "$.compression";
            if (project.FolderPicker is not null && format is not (Bundle.DeduplicatedSolidFormat or Bundle.OptimizedSolidFormat))
            {
                requiredEngine = (Type: "Folder picker selection", Version: new Version(0, 1, 10));
                requiredField = "$.folderPicker";
            }
            if (requiredEngine.Version is { } minimumVersion)
            {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(setupPath);
                var version = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
                if (info.ProductName != "RelaxPack.Bootstrapper" || version < minimumVersion)
                    throw ProjectValidation.Error(requiredField, $"{requiredEngine.Type} requires RelaxPack Bootstrapper {minimumVersion} or later. Publish a current engine and retry the build.");
            }
            string payload = Path.Combine(staging, "payload.tmp");
            Manifest manifest;
            using (var zip = ZipFile.Open(payload, ZipArchiveMode.Create))
            {
                using var dedupPortable = project.PortableZip && format is Bundle.DeduplicatedSolidFormat or Bundle.OptimizedSolidFormat
                    ? ZipFile.Open(Path.Combine(staging, portable), ZipArchiveMode.Create)
                    : null;
                manifest = new Manifest(format, project.Product,
                    WriteFiles(zip, plan, compression, format, dedupPortable, staging), project.RuntimeRequirements,
                    project.Licenses, project.Branding, project.Components, ComponentTranslations: project.ComponentTranslations,
                    InstallDirectory: project.InstallDirectory, Shortcuts: project.Shortcuts, Registry: project.Registry,
                    EnvironmentVariables: project.EnvironmentVariables, Actions: project.Actions, Scope: project.Scope,
                    Services: project.Services, RegisterInstalledApp: project.RegisterInstalledApp,
                    InstallerCatalogs: project.InstallerCatalogs, InstalledAppIcon: project.InstalledAppIcon,
                    LaunchAfterInstall: project.LaunchAfterInstall, Drivers: project.Drivers, DriverValidationOnly: driverValidationOnly,
                    DriverStoreDeployment: driverStoreDeployment, DriverDeviceDeployment: driverDeviceDeployment,
                    SharedDriverClaims: driverStoreDeployment, DriverUpgradeRecovery: driverStoreDeployment,
                    FolderPicker: project.FolderPicker);
                using var entry = CreateEntry(zip, Bundle.ManifestName).Open();
                JsonSerializer.Serialize(entry, manifest, PackJson.Default.Manifest);
            }

            if (project.Icon is not null)
                ExecutableIcon.Embed(setupPath, Path.GetFullPath(project.Icon, Path.GetDirectoryName(Path.GetFullPath(projectPath))!));
            using (var output = new FileStream(setupPath, FileMode.Append))
            using (var zip = File.OpenRead(payload))
                Bundle.Append(output, zip);
            string? signedChecksum = null;
            if (signing is not null)
            {
                signing.Sign(setupPath);
                var signed = Inspect(setupPath);
                if (!signed.HasCertificateTable)
                    throw new InvalidDataException("SignTool did not append a PE certificate table.");
                var expectedManifest = JsonSerializer.SerializeToUtf8Bytes(manifest, PackJson.Default.Manifest);
                var signedManifest = JsonSerializer.SerializeToUtf8Bytes(signed.Manifest, PackJson.Default.Manifest);
                if (!expectedManifest.AsSpan().SequenceEqual(signedManifest))
                    throw new InvalidDataException("The installer manifest changed during signing.");
                signedChecksum = signed.Sha256;
            }
            var artifacts = new List<string> { installer };
            if (project.PortableZip && format is not (Bundle.DeduplicatedSolidFormat or Bundle.OptimizedSolidFormat))
            {
                using var inputZip = ZipFile.OpenRead(payload);
                using var portableZip = ZipFile.Open(Path.Combine(staging, portable), ZipArchiveMode.Create);
                var buffer = new byte[128 * 1024];
                Bundle.ReadFiles(inputZip, manifest.Format, manifest.Files, (file, input) =>
                {
                    using var output = CreateEntry(portableZip, file.Path, compression).Open();
                    long remaining = file.Bytes;
                    while (remaining > 0)
                    {
                        int count = Bundle.ReadPayload(input, buffer.AsSpan(0, (int)Math.Min(remaining, buffer.Length)));
                        if (count == 0)
                            throw new InvalidDataException("Package entry was shorter than its manifest.");
                        output.Write(buffer, 0, count);
                        remaining -= count;
                    }
                }, (_, _) => throw new InvalidDataException("Unexpected deduplicated portable payload."));
            }
            if (project.PortableZip)
                artifacts.Add(portable);
            File.Delete(payload);
            string checksums = "SHA256SUMS.txt";
            BuildArtifact Describe(string name)
            {
                using var stream = File.OpenRead(Path.Combine(staging, name));
                if (name == installer && signedChecksum is not null)
                    return new(Path.Combine(outputPath, name), stream.Length, signedChecksum);
                return new(Path.Combine(outputPath, name), stream.Length, Convert.ToHexStringLower(SHA256.HashData(stream)));
            }
            var details = artifacts.Select(Describe).ToArray();
            File.WriteAllLines(Path.Combine(staging, checksums), details.Select(item => $"{item.Sha256} *{Path.GetFileName(item.Path)}"));
            var checksumArtifact = Describe(checksums);
            Directory.Move(staging, outputPath);
            return [.. details, checksumArtifact];
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".xml", ".txt", ".md", ".config", ".yaml", ".yml", ".ini", ".csv", ".tsv",
        ".html", ".htm", ".css", ".js", ".mjs", ".cjs", ".ts", ".svg", ".inf", ".ps1", ".psm1",
        ".psd1", ".cmd", ".bat", ".reg", ".sql", ".log", ".resx", ".xaml", ".csproj", ".props",
        ".targets", ".manifest"
    };

    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dll", ".exe", ".sys", ".ocx", ".pyd", ".node", ".so", ".pdb", ".lib", ".winmd"
    };

    private static readonly HashSet<string> BcjExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dll", ".exe", ".sys", ".ocx", ".pyd", ".node"
    };

    private static readonly HashSet<string> IncompressibleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".ico", ".avif", ".mp3", ".mp4", ".m4a", ".m4v",
        ".webm", ".ogg", ".opus", ".flac", ".aac", ".woff", ".woff2", ".zip", ".7z", ".gz", ".bz2",
        ".xz", ".br", ".zst", ".rar", ".cab", ".pak", ".asar", ".nupkg", ".jar", ".apk"
    };

    private const int InMemoryDedupThresholdBytes = 4 * 1024 * 1024;
    private const long MaxDedupOwnerCacheBytes = 32 * 1024 * 1024;
    private const int SolidBrotliQuality = 7;
    private const int SolidBrotliMaxQuality = 11;
    private const int SolidBrotliWindow = 24;

    private static int SolidAffinityBucket(string path)
    {
        string extension = Path.GetExtension(path);
        if (TextExtensions.Contains(extension))
            return 0;
        if (BinaryExtensions.Contains(extension))
            return 1;
        if (IncompressibleExtensions.Contains(extension))
            return 3;
        return 2;
    }

    private static PlannedFile[] OrderSolidGroup(IEnumerable<PlannedFile> group) =>
        group.OrderBy(file => SolidAffinityBucket(file.Destination))
            .ThenBy(file => Path.GetExtension(file.Destination), StringComparer.OrdinalIgnoreCase)
            .ThenBy(file => Path.GetFileName(file.Destination), StringComparer.OrdinalIgnoreCase)
            .ThenBy(file => file.Destination, StringComparer.Ordinal)
            .ToArray();

    private static PayloadFile[] WriteFiles(ZipArchive zip, PlannedFile[] plan, CompressionLevel compression,
        int format, ZipArchive? dedupPortable, string staging)
    {
        if (format == Bundle.OptimizedSolidFormat)
            return WriteOptimizedSolidFiles(zip, plan, dedupPortable, staging);

        var result = new List<PayloadFile>(plan.Length);
        if (format is Bundle.SolidFormat or Bundle.DeduplicatedSolidFormat)
        {
            var groups = plan.GroupBy(file => Bundle.SolidEntryName(file.Component), StringComparer.Ordinal)
                .Select(group => (EntryName: group.Key, Files: OrderSolidGroup(group)))
                .ToArray();
            if (groups.Length > 1 && dedupPortable is null)
            {
                var groupResults = new PayloadFile[groups.Length][];
                var tempPaths = new string[groups.Length];
                try
                {
                    Parallel.For(0, groups.Length, index =>
                    {
                        var group = groups[index];
                        string tempPath = Path.Combine(staging, $"solid-{index}.tmp");
                        tempPaths[index] = tempPath;
                        var groupList = new List<PayloadFile>(group.Files.Length);
                        var localBuffer = new byte[128 * 1024];
                        using (var tempStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        using (var encoder = new SolidBrotliWriteStream(tempStream, SolidBrotliQuality, SolidBrotliWindow))
                        {
                            if (format == Bundle.DeduplicatedSolidFormat)
                                WriteDeduplicatedGroup(group.Files, encoder, null, groupList, localBuffer);
                            else
                                foreach (var file in group.Files)
                                    WriteFileToStream(file, encoder, groupList, localBuffer);
                        }
                        groupResults[index] = groupList.ToArray();
                    });
                    var copyBuffer = new byte[128 * 1024];
                    for (int index = 0; index < groups.Length; index++)
                    {
                        using (var entry = CreateEntry(zip, groups[index].EntryName, CompressionLevel.NoCompression).Open())
                        using (var tempStream = File.OpenRead(tempPaths[index]))
                        {
                            int read;
                            while ((read = tempStream.Read(copyBuffer)) != 0)
                                entry.Write(copyBuffer, 0, read);
                        }
                        result.AddRange(groupResults[index]);
                    }
                }
                finally
                {
                    foreach (string? tempPath in tempPaths)
                        if (tempPath is not null && File.Exists(tempPath))
                            File.Delete(tempPath);
                }
            }
            else
            {
                var buffer = new byte[128 * 1024];
                foreach (var group in groups)
                {
                    using var entry = CreateEntry(zip, group.EntryName, CompressionLevel.NoCompression).Open();
                    using var encoder = new SolidBrotliWriteStream(entry, SolidBrotliQuality, SolidBrotliWindow);
                    if (format == Bundle.DeduplicatedSolidFormat)
                        WriteDeduplicatedGroup(group.Files, encoder, dedupPortable, result, buffer);
                    else
                        foreach (var file in group.Files)
                            WriteFileToStream(file, encoder, result, buffer);
                }
            }
        }
        else
        {
            var buffer = new byte[128 * 1024];
            foreach (var file in plan)
            {
                using var entry = CreateEntry(zip, "files/" + file.Destination, compression).Open();
                WriteFileToStream(file, entry, result, buffer);
            }
        }
        return result.ToArray();
    }

    private static PayloadFile[] WriteOptimizedSolidFiles(ZipArchive zip, PlannedFile[] plan, ZipArchive? portable, string staging)
    {
        var result = new List<PayloadFile>(plan.Length);
        var buffer = new byte[128 * 1024];

        var storedFiles = new List<PlannedFile>();
        var solidCandidates = new List<PlannedFile>();
        foreach (var file in plan)
        {
            Paths.NoLinks(file.Source);
            long length = new FileInfo(file.Source).Length;
            if (length > 0 && IncompressibleExtensions.Contains(Path.GetExtension(file.Destination)))
                storedFiles.Add(file);
            else
                solidCandidates.Add(file);
        }

        // 1. Write incompressible/high-entropy files directly as deduplicated Store entries (cross-component).
        var storedOwners = new Dictionary<(long, string), (string Source, byte[]? Bytes)>();
        long cachedStoredBytes = 0;
        byte[]? storedComparison = null;
        foreach (var file in storedFiles)
        {
            Paths.NoLinks(file.Source);
            using var input = File.OpenRead(file.Source);
            long fileLength = input.Length;
            byte[]? inMemory = null;
            string digest;
            if (fileLength <= InMemoryDedupThresholdBytes)
            {
                inMemory = new byte[(int)fileLength];
                input.ReadExactly(inMemory);
                if (input.ReadByte() != -1)
                    throw new InvalidDataException($"Payload changed during compression: {file.Destination}");
                digest = Convert.ToHexStringLower(SHA256.HashData(inMemory));
            }
            else
            {
                digest = Convert.ToHexStringLower(SHA256.HashData(input));
                input.Position = 0;
            }
            var item = new PayloadFile(file.Destination, fileLength, digest, file.Component, Stored: true, Bcj: false);
            var key = Bundle.ContentKey(item);
            bool unique = !storedOwners.ContainsKey(key);
            using var portableEntry = portable is not null ? CreateEntry(portable, item.Path).Open() : null;
            if (!unique)
            {
                VerifyAndWriteDuplicate(item, input, inMemory, storedOwners[key], portableEntry, buffer, ref storedComparison);
            }
            else
            {
                byte[]? cached = null;
                if (inMemory is not null && cachedStoredBytes + inMemory.Length <= MaxDedupOwnerCacheBytes)
                {
                    cached = inMemory;
                    cachedStoredBytes += inMemory.Length;
                }
                storedOwners.Add(key, (file.Source, cached));
                using var entry = CreateEntry(zip, Bundle.StoredEntryName(item.Sha256), CompressionLevel.NoCompression).Open();
                if (inMemory is not null)
                {
                    entry.Write(inMemory);
                    portableEntry?.Write(inMemory);
                }
                else
                {
                    StreamUniqueToEncoder(item, input, entry, portableEntry, buffer, useBcj: false);
                }
            }
            result.Add(item);
        }

        // 2. Partition remaining solid files into base group (always first) and optional component groups.
        var allGroups = solidCandidates
            .GroupBy(file => Bundle.SolidEntryName(file.Component), StringComparer.Ordinal)
            .OrderBy(group => group.Key == Bundle.SolidEntryName(null) ? 0 : 1)
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => (EntryName: group.Key, IsBase: group.Key == Bundle.SolidEntryName(null), Files: OrderSolidGroup(group)))
            .ToArray();

        var baseOwners = new Dictionary<(long, string), (string Source, byte[]? Bytes)>();
        int startOptional = 0;
        if (allGroups.Length > 0 && allGroups[0].IsBase)
        {
            var baseGroup = allGroups[0];
            using (var entry = CreateEntry(zip, baseGroup.EntryName, CompressionLevel.NoCompression).Open())
            using (var encoder = new SolidBrotliWriteStream(entry, SolidBrotliMaxQuality, SolidBrotliWindow))
                WriteOptimizedSolidGroup(baseGroup.Files, encoder, portable, result, buffer, baseOwners, recordBaseOwners: true);
            startOptional = 1;
        }

        int optionalCount = allGroups.Length - startOptional;
        if (optionalCount == 0)
            return result.ToArray();

        // 3. Compress optional component groups (reusing baseOwners across components; parallel when no portable ZIP).
        if (optionalCount > 1 && portable is null)
        {
            var groupResults = new PayloadFile[optionalCount][];
            var tempPaths = new string?[optionalCount];
            var hasStream = new bool[optionalCount];
            try
            {
                Parallel.For(0, optionalCount, i =>
                {
                    var group = allGroups[startOptional + i];
                    string tempPath = Path.Combine(staging, $"solid4-{i}.tmp");
                    tempPaths[i] = tempPath;
                    var groupList = new List<PayloadFile>(group.Files.Length);
                    var localBuffer = new byte[128 * 1024];
                    bool wroteAny;
                    using (var tempStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var encoder = new SolidBrotliWriteStream(tempStream, SolidBrotliMaxQuality, SolidBrotliWindow))
                        wroteAny = WriteOptimizedSolidGroup(group.Files, encoder, null, groupList, localBuffer, baseOwners, recordBaseOwners: false);
                    hasStream[i] = wroteAny;
                    groupResults[i] = groupList.ToArray();
                });

                for (int i = 0; i < optionalCount; i++)
                {
                    if (hasStream[i])
                    {
                        using var entry = CreateEntry(zip, allGroups[startOptional + i].EntryName, CompressionLevel.NoCompression).Open();
                        using var tempStream = File.OpenRead(tempPaths[i]!);
                        int read;
                        while ((read = tempStream.Read(buffer)) != 0)
                            entry.Write(buffer, 0, read);
                    }
                    result.AddRange(groupResults[i]);
                }
            }
            finally
            {
                foreach (string? tempPath in tempPaths)
                    if (tempPath is not null && File.Exists(tempPath))
                        File.Delete(tempPath);
            }
        }
        else
        {
            for (int i = startOptional; i < allGroups.Length; i++)
            {
                var group = allGroups[i];
                string tempPath = Path.Combine(staging, $"solid4-seq-{i}.tmp");
                try
                {
                    bool wroteAny;
                    using (var tempStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var encoder = new SolidBrotliWriteStream(tempStream, SolidBrotliMaxQuality, SolidBrotliWindow))
                        wroteAny = WriteOptimizedSolidGroup(group.Files, encoder, portable, result, buffer, baseOwners, recordBaseOwners: false);
                    if (wroteAny)
                    {
                        using var entry = CreateEntry(zip, group.EntryName, CompressionLevel.NoCompression).Open();
                        using var tempStream = File.OpenRead(tempPath);
                        int read;
                        while ((read = tempStream.Read(buffer)) != 0)
                            entry.Write(buffer, 0, read);
                    }
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        return result.ToArray();
    }

    private static bool WriteOptimizedSolidGroup(PlannedFile[] group, Stream encoder, ZipArchive? portable,
        List<PayloadFile> result, byte[] buffer, Dictionary<(long, string), (string Source, byte[]? Bytes)> baseOwners,
        bool recordBaseOwners)
    {
        var groupOwners = new Dictionary<(long, string), (string Source, byte[]? Bytes)>();
        long cachedGroupBytes = 0;
        byte[]? comparison = null;
        bool wroteAnyUnique = false;

        foreach (var file in group)
        {
            Paths.NoLinks(file.Source);
            using var input = File.OpenRead(file.Source);
            long fileLength = input.Length;
            byte[]? inMemory = null;
            string digest;
            if (fileLength <= InMemoryDedupThresholdBytes)
            {
                inMemory = new byte[(int)fileLength];
                input.ReadExactly(inMemory);
                if (input.ReadByte() != -1)
                    throw new InvalidDataException($"Payload changed during compression: {file.Destination}");
                digest = Convert.ToHexStringLower(SHA256.HashData(inMemory));
            }
            else
            {
                digest = Convert.ToHexStringLower(SHA256.HashData(input));
                input.Position = 0;
            }

            var key = (fileLength, digest);
            bool foundLocal = groupOwners.TryGetValue(key, out var ownerInfo);
            bool foundBase = !foundLocal && !recordBaseOwners && baseOwners.TryGetValue(key, out ownerInfo);
            bool useBcj = !foundLocal && !foundBase && fileLength >= 5 && BcjExtensions.Contains(Path.GetExtension(file.Destination));

            var item = new PayloadFile(file.Destination, fileLength, digest, file.Component, Stored: false, Bcj: useBcj);
            using var portableEntry = portable is not null ? CreateEntry(portable, item.Path).Open() : null;

            if (foundLocal || foundBase)
            {
                VerifyAndWriteDuplicate(item, input, inMemory, ownerInfo, portableEntry, buffer, ref comparison);
            }
            else
            {
                wroteAnyUnique = true;
                byte[]? cached = null;
                if (inMemory is not null && cachedGroupBytes + inMemory.Length <= MaxDedupOwnerCacheBytes)
                {
                    cached = inMemory;
                    cachedGroupBytes += inMemory.Length;
                }
                groupOwners.Add(key, (file.Source, cached));
                if (recordBaseOwners)
                    baseOwners.TryAdd(key, (file.Source, cached));

                if (inMemory is not null)
                {
                    if (useBcj)
                    {
                        using var bcj = new BcjFilter.EncodeStream(encoder);
                        bcj.Write(inMemory);
                    }
                    else
                    {
                        encoder.Write(inMemory);
                    }
                    portableEntry?.Write(inMemory);
                }
                else
                {
                    StreamUniqueToEncoder(item, input, encoder, portableEntry, buffer, useBcj);
                }
            }
            result.Add(item);
        }
        return wroteAnyUnique;
    }

    private static void VerifyAndWriteDuplicate(PayloadFile item, FileStream input, byte[]? inMemory,
        (string Source, byte[]? Bytes) ownerInfo, Stream? portableEntry, byte[] buffer, ref byte[]? comparison)
    {
        var (ownerPath, ownerBytes) = ownerInfo;
        if (inMemory is not null && ownerBytes is not null)
        {
            if (!inMemory.AsSpan().SequenceEqual(ownerBytes))
                throw new InvalidDataException($"Duplicate payload content changed: {item.Path}");
            portableEntry?.Write(inMemory);
            return;
        }
        Paths.NoLinks(ownerPath);
        using var owner = File.OpenRead(ownerPath);
        comparison ??= new byte[buffer.Length];
        if (inMemory is not null)
        {
            int offset = 0;
            while (offset < inMemory.Length)
            {
                int count = Math.Min(inMemory.Length - offset, comparison.Length);
                owner.ReadExactly(comparison.AsSpan(0, count));
                if (!inMemory.AsSpan(offset, count).SequenceEqual(comparison.AsSpan(0, count)))
                    throw new InvalidDataException($"Duplicate payload content changed: {item.Path}");
                offset += count;
            }
            if (owner.ReadByte() != -1)
                throw new InvalidDataException($"Duplicate payload length changed: {item.Path}");
            portableEntry?.Write(inMemory);
        }
        else
        {
            long remaining = item.Bytes;
            while (remaining > 0)
            {
                int count = (int)Math.Min(remaining, buffer.Length);
                input.ReadExactly(buffer.AsSpan(0, count));
                owner.ReadExactly(comparison.AsSpan(0, count));
                if (!buffer.AsSpan(0, count).SequenceEqual(comparison.AsSpan(0, count)))
                    throw new InvalidDataException($"Duplicate payload content changed: {item.Path}");
                portableEntry?.Write(buffer, 0, count);
                remaining -= count;
            }
            if (owner.ReadByte() != -1 || input.ReadByte() != -1)
                throw new InvalidDataException($"Duplicate payload length changed: {item.Path}");
        }
    }

    private static void StreamUniqueToEncoder(PayloadFile item, FileStream input, Stream encoder, Stream? portableEntry,
        byte[] buffer, bool useBcj)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var bcj = useBcj ? new BcjFilter.EncodeStream(encoder) : null;
        Stream target = bcj ?? encoder;
        long remaining = item.Bytes;
        while (remaining > 0)
        {
            int count = (int)Math.Min(remaining, buffer.Length);
            input.ReadExactly(buffer.AsSpan(0, count));
            target.Write(buffer, 0, count);
            portableEntry?.Write(buffer, 0, count);
            hash.AppendData(buffer, 0, count);
            remaining -= count;
        }
        if (input.ReadByte() != -1 || Convert.ToHexStringLower(hash.GetHashAndReset()) != item.Sha256)
            throw new InvalidDataException($"Payload changed during compression: {item.Path}");
    }

    private static void WriteFileToStream(PlannedFile file, Stream entry, List<PayloadFile> result, byte[] buffer)
    {
        Paths.NoLinks(file.Source);
        using var input = File.OpenRead(file.Source);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int count;
        long length = 0;
        while ((count = input.Read(buffer)) != 0)
        {
            entry.Write(buffer, 0, count);
            hash.AppendData(buffer, 0, count);
            length += count;
        }
        result.Add(new PayloadFile(file.Destination, length, Convert.ToHexStringLower(hash.GetHashAndReset()), file.Component));
    }

    private static void WriteDeduplicatedGroup(IEnumerable<PlannedFile> group, Stream encoder, ZipArchive? portable,
        List<PayloadFile> result, byte[] buffer)
    {
        var owners = new Dictionary<(long, string), (string Source, byte[]? Bytes)>();
        long cachedOwnerBytes = 0;
        byte[]? comparison = null;
        foreach (var file in group)
        {
            Paths.NoLinks(file.Source);
            using var input = File.OpenRead(file.Source);
            long fileLength = input.Length;
            byte[]? inMemory = null;
            string digest;
            if (fileLength <= InMemoryDedupThresholdBytes)
            {
                inMemory = new byte[(int)fileLength];
                input.ReadExactly(inMemory);
                if (input.ReadByte() != -1)
                    throw new InvalidDataException($"Payload changed during compression: {file.Destination}");
                digest = Convert.ToHexStringLower(SHA256.HashData(inMemory));
            }
            else
            {
                digest = Convert.ToHexStringLower(SHA256.HashData(input));
                input.Position = 0;
            }
            var item = new PayloadFile(file.Destination, fileLength, digest, file.Component);
            var key = Bundle.ContentKey(item);
            bool unique = !owners.ContainsKey(key);
            if (unique)
            {
                byte[]? cached = null;
                if (inMemory is not null && cachedOwnerBytes + inMemory.Length <= MaxDedupOwnerCacheBytes)
                {
                    cached = inMemory;
                    cachedOwnerBytes += inMemory.Length;
                }
                owners.Add(key, (file.Source, cached));
            }
            using var portableEntry = portable is not null ? CreateEntry(portable, item.Path).Open() : null;
            if (!unique)
            {
                var (ownerPath, ownerBytes) = owners[key];
                if (inMemory is not null && ownerBytes is not null)
                {
                    if (!inMemory.AsSpan().SequenceEqual(ownerBytes))
                        throw new InvalidDataException($"Duplicate payload content changed: {item.Path}");
                    portableEntry?.Write(inMemory);
                }
                else
                {
                    Paths.NoLinks(ownerPath);
                    using var owner = File.OpenRead(ownerPath);
                    comparison ??= new byte[buffer.Length];
                    if (inMemory is not null)
                    {
                        int offset = 0;
                        while (offset < inMemory.Length)
                        {
                            int count = Math.Min(inMemory.Length - offset, comparison.Length);
                            owner.ReadExactly(comparison.AsSpan(0, count));
                            if (!inMemory.AsSpan(offset, count).SequenceEqual(comparison.AsSpan(0, count)))
                                throw new InvalidDataException($"Duplicate payload content changed: {item.Path}");
                            offset += count;
                        }
                        if (owner.ReadByte() != -1)
                            throw new InvalidDataException($"Duplicate payload length changed: {item.Path}");
                        portableEntry?.Write(inMemory);
                    }
                    else
                    {
                        long remaining = item.Bytes;
                        while (remaining > 0)
                        {
                            int count = (int)Math.Min(remaining, buffer.Length);
                            input.ReadExactly(buffer.AsSpan(0, count));
                            owner.ReadExactly(comparison.AsSpan(0, count));
                            if (!buffer.AsSpan(0, count).SequenceEqual(comparison.AsSpan(0, count)))
                                throw new InvalidDataException($"Duplicate payload content changed: {item.Path}");
                            portableEntry?.Write(buffer, 0, count);
                            remaining -= count;
                        }
                        if (owner.ReadByte() != -1 || input.ReadByte() != -1)
                            throw new InvalidDataException($"Duplicate payload length changed: {item.Path}");
                    }
                }
            }
            else if (inMemory is not null)
            {
                encoder.Write(inMemory);
                portableEntry?.Write(inMemory);
            }
            else
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long remaining = item.Bytes;
                while (remaining > 0)
                {
                    int count = (int)Math.Min(remaining, buffer.Length);
                    input.ReadExactly(buffer.AsSpan(0, count));
                    encoder.Write(buffer, 0, count);
                    portableEntry?.Write(buffer, 0, count);
                    hash.AppendData(buffer, 0, count);
                    remaining -= count;
                }
                if (input.ReadByte() != -1 || Convert.ToHexStringLower(hash.GetHashAndReset()) != item.Sha256)
                    throw new InvalidDataException($"Payload changed during compression: {item.Path}");
            }
            result.Add(item);
        }
    }

    private static ZipArchiveEntry CreateEntry(ZipArchive zip, string name, CompressionLevel compression = CompressionLevel.Optimal)
    {
        var entry = zip.CreateEntry(name, compression);
        entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return entry;
    }

    private sealed class SolidBrotliWriteStream : Stream
    {
        private readonly Stream output;
        private BrotliEncoder encoder;
        private readonly byte[] buffer = new byte[64 * 1024];
        private bool disposed;

        public SolidBrotliWriteStream(Stream output, int quality, int window)
        {
            this.output = output;
            encoder = new BrotliEncoder(quality, window);
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Write(byte[] source, int offset, int count) => Write(source.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> source)
        {
            while (!source.IsEmpty)
            {
                var status = encoder.Compress(source, buffer, out int consumed, out int written, isFinalBlock: false);
                if (status == System.Buffers.OperationStatus.InvalidData)
                    throw new InvalidDataException("Brotli compression failed.");
                if (written > 0)
                    output.Write(buffer, 0, written);
                source = source[consumed..];
            }
        }

        public override void Flush()
        {
            while (true)
            {
                var status = encoder.Flush(buffer, out int written);
                if (written > 0)
                    output.Write(buffer, 0, written);
                if (status != System.Buffers.OperationStatus.DestinationTooSmall)
                    break;
            }
            output.Flush();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                try
                {
                    while (true)
                    {
                        var status = encoder.Compress(ReadOnlySpan<byte>.Empty, buffer, out _, out int written, isFinalBlock: true);
                        if (written > 0)
                            output.Write(buffer, 0, written);
                        if (status == System.Buffers.OperationStatus.Done)
                            break;
                        if (status == System.Buffers.OperationStatus.InvalidData)
                            throw new InvalidDataException("Brotli finalization failed.");
                    }
                }
                finally
                {
                    encoder.Dispose();
                }
            }
            base.Dispose(disposing);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
