using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace KKCardsInfo.Core.Mods;

public sealed record ModScanProgress(int Processed, int Total, string FilePath);

public static class ModScanner
{
    private const int MaxManifestBytes = 4 * 1024 * 1024;

    public static ModSet ScanFolder(string folder, CancellationToken cancellationToken = default, IProgress<ModScanProgress>? progress = null, int maxDegreeOfParallelism = 1) =>
        ScanFolders(new[] { folder }, cancellationToken, progress, maxDegreeOfParallelism);

    public static ModSet ScanFolders(IEnumerable<string> folders, CancellationToken cancellationToken = default, IProgress<ModScanProgress>? progress = null, int maxDegreeOfParallelism = 1)
    {
        var diagnostics = new List<ModDiagnostic>();
        var roots = new List<string>();
        foreach (var folder in folders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(folder))
                continue;

            try
            {
                var fullPath = Path.GetFullPath(folder);
                if (!roots.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
                    roots.Add(fullPath);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
            {
                diagnostics.Add(new ModDiagnostic
                {
                    FilePath = folder,
                    Kind = ModDiagnosticKind.Other,
                    Severity = ModDiagnosticSeverity.Warning,
                    Message = $"Invalid mods folder path: {ex.Message}"
                });
            }
        }

        var candidateFiles = new List<(string Root, string Path, bool Disabled)>();

        foreach (var root in roots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(root))
            {
                diagnostics.Add(new ModDiagnostic
                {
                    FilePath = root,
                    Kind = ModDiagnosticKind.Other,
                    Severity = ModDiagnosticSeverity.Warning,
                    Message = "Mods folder does not exist."
                });
                continue;
            }

            try
            {
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    ReturnSpecialDirectories = false,
                    MatchCasing = MatchCasing.PlatformDefault
                };

                foreach (var file in Directory.EnumerateFiles(root, "*", options))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (IsModArchive(file, out var disabled))
                        candidateFiles.Add((root, file, disabled));
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                diagnostics.Add(new ModDiagnostic
                {
                    FilePath = root,
                    Kind = ModDiagnosticKind.Other,
                    Severity = ModDiagnosticSeverity.Warning,
                    Message = $"Could not enumerate mods folder: {ex.Message}"
                });
            }
        }

        candidateFiles.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
        var mods = new List<ModInfo>();
        var workerCount = Math.Min(Math.Max(1, maxDegreeOfParallelism), Math.Max(1, candidateFiles.Count));

        if (workerCount <= 1)
        {
            var processed = 0;
            foreach (var candidate in candidateFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                processed++;
                var mod = TryReadMod(candidate.Root, candidate.Path, candidate.Disabled, diagnostics);
                if (mod != null)
                {
                    mods.Add(mod);
                    AddDisabledDiagnostic(mod, diagnostics);
                }
                progress?.Report(new ModScanProgress(processed, candidateFiles.Count, candidate.Path));
            }
        }
        else
        {
            var results = new ModInfo?[candidateFiles.Count];
            var resultDiagnostics = new List<ModDiagnostic>?[candidateFiles.Count];
            var completed = 0;
            Parallel.For(
                0,
                candidateFiles.Count,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = workerCount,
                    CancellationToken = cancellationToken
                },
                index =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var candidate = candidateFiles[index];
                    var localDiagnostics = new List<ModDiagnostic>();
                    var mod = TryReadMod(candidate.Root, candidate.Path, candidate.Disabled, localDiagnostics);
                    if (mod != null)
                        AddDisabledDiagnostic(mod, localDiagnostics);
                    results[index] = mod;
                    resultDiagnostics[index] = localDiagnostics;
                    var done = Interlocked.Increment(ref completed);
                    progress?.Report(new ModScanProgress(done, candidateFiles.Count, candidate.Path));
                });

            for (var i = 0; i < candidateFiles.Count; i++)
            {
                if (results[i] != null)
                    mods.Add(results[i]!);
                if (resultDiagnostics[i] != null)
                    diagnostics.AddRange(resultDiagnostics[i]!);
            }
        }

        ResolveDuplicates(mods, diagnostics);

        return new ModSet
        {
            Roots = roots,
            Mods = mods,
            Diagnostics = diagnostics,
            ScannedAtUtc = DateTime.UtcNow
        };
    }

    public static ModMergeResult MergeAddition(ModSet existing, ModSet incoming)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(incoming);

        var skipped = new List<SkippedMod>();
        var existingPaths = new HashSet<string>(existing.Mods.Select(m => m.FilePath), StringComparer.OrdinalIgnoreCase);
        var existingNonDisabled = existing.Mods.Where(m => !m.IsDisabled).ToList();
        var merged = existing.Mods.Select(Clone).ToList();
        var skippedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in incoming.Mods)
        {
            if (existingPaths.Contains(candidate.FilePath))
            {
                var existingCopy = existing.Mods.First(m =>
                    string.Equals(m.FilePath, candidate.FilePath, StringComparison.OrdinalIgnoreCase));
                skipped.Add(ToSkipped(candidate, existingCopy.FilePath));
                skippedPaths.Add(candidate.FilePath);
                continue;
            }

            if (!candidate.IsDisabled)
            {
                var existingMatch = existingNonDisabled.FirstOrDefault(m =>
                    string.Equals(m.Guid.Trim(), candidate.Guid.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    ManifestVersionComparer.CompareVersions(m.Version, candidate.Version) == 0);
                if (existingMatch != null)
                {
                    skipped.Add(ToSkipped(candidate, existingMatch.FilePath));
                    skippedPaths.Add(candidate.FilePath);
                    continue;
                }
            }

            merged.Add(Clone(candidate));
        }

        var roots = existing.Roots
            .Concat(incoming.Roots)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var diagnostics = existing.Diagnostics
            .Where(d => d.Kind != ModDiagnosticKind.Duplicate)
            .Concat(incoming.Diagnostics.Where(d =>
                d.Kind != ModDiagnosticKind.Duplicate &&
                !skippedPaths.Contains(d.FilePath)))
            .ToList();

        ResolveDuplicates(merged, diagnostics);

        var allSkipped = existing.SkippedMods.Concat(skipped).ToList();
        return new ModMergeResult
        {
            Set = new ModSet
            {
                Roots = roots,
                Mods = merged,
                Diagnostics = diagnostics,
                SkippedMods = allSkipped,
                ScannedAtUtc = DateTime.UtcNow
            },
            Skipped = skipped
        };
    }

    public static ModSet RemoveMods(ModSet existing, IEnumerable<string> removedFilePaths)
    {
        ArgumentNullException.ThrowIfNull(existing);
        var removed = new HashSet<string>(removedFilePaths, StringComparer.OrdinalIgnoreCase);
        if (removed.Count == 0)
            return existing;

        var mods = existing.Mods
            .Where(m => !removed.Contains(m.FilePath))
            .Select(Clone)
            .ToList();

        var diagnostics = existing.Diagnostics
            .Where(d => d.Kind != ModDiagnosticKind.Duplicate && !removed.Contains(d.FilePath))
            .ToList();

        ResolveDuplicates(mods, diagnostics);

        return new ModSet
        {
            Roots = existing.Roots,
            Mods = mods,
            Diagnostics = diagnostics,
            SkippedMods = existing.SkippedMods,
            ScannedAtUtc = DateTime.UtcNow
        };
    }

    private static SkippedMod ToSkipped(ModInfo skipped, string existingPath) =>
        new(skipped.Guid, skipped.Name, skipped.Version, skipped.FilePath, skipped.RelativePath, existingPath);

    private static ModInfo Clone(ModInfo mod) => new()
    {
        Guid = mod.Guid,
        Name = mod.Name,
        Version = mod.Version,
        Author = mod.Author,
        Website = mod.Website,
        Description = mod.Description,
        Games = mod.Games,
        Migrations = mod.Migrations,
        MaterialEditorShaderNames = mod.MaterialEditorShaderNames,
        UncensorSelectorIds = mod.UncensorSelectorIds,
        UncensorSelectorMigrations = mod.UncensorSelectorMigrations,
        IsUncensorSelectorBase = mod.IsUncensorSelectorBase,
        FilePath = mod.FilePath,
        RelativePath = mod.RelativePath,
        FileSizeBytes = mod.FileSizeBytes,
        LastWriteTimeUtc = mod.LastWriteTimeUtc,
        IsDisabled = mod.IsDisabled,
        IsActive = mod.IsActive,
        ShadowedBy = mod.ShadowedBy,
        Warnings = mod.Warnings
    };

    public static bool IsModArchive(string path, out bool disabled)
    {
        var name = Path.GetFileName(path);
        if (name.EndsWith(".zipmod", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            disabled = false;
            return true;
        }

        if (name.EndsWith(".zi_mod", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".zi_", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".zipmod.disabled", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".zip.disabled", StringComparison.OrdinalIgnoreCase))
        {
            disabled = true;
            return true;
        }

        disabled = false;
        return false;
    }

    private static void AddDisabledDiagnostic(ModInfo mod, List<ModDiagnostic> diagnostics)
    {
        if (!mod.IsDisabled)
            return;
        diagnostics.Add(new ModDiagnostic
        {
            FilePath = mod.FilePath,
            RelativePath = mod.RelativePath,
            Kind = ModDiagnosticKind.Disabled,
            Severity = ModDiagnosticSeverity.Info,
            Message = "Disabled mod file; the game will not load it.",
            ModGuid = mod.Guid
        });
    }

    private static ModInfo? TryReadMod(string root, string path, bool disabled, List<ModDiagnostic> diagnostics)
    {
        var relative = Path.GetRelativePath(root, path);
        string guid;
        string? name;
        string? version;
        string? author;
        string? website;
        string? description;
        List<string> games;
        List<ModMigration> migrations;
        List<string> materialEditorShaderNames;
        List<UncensorSelectorId> uncensorSelectorIds;
        List<UncensorSelectorMigration> uncensorSelectorMigrations;
        bool isUncensorSelectorBase;
        List<string> warnings;

        try
        {
            var fileInfo = new FileInfo(path);
            using var fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.RandomAccess);
            using var archive = new ZipArchive(fileStream, ZipArchiveMode.Read, leaveOpen: false);

            var entry = archive.GetEntry("manifest.xml");
            if (entry == null)
            {
                var nested = archive.Entries.FirstOrDefault(e =>
                    e.FullName.EndsWith("/manifest.xml", StringComparison.OrdinalIgnoreCase));
                var wrongCase = archive.Entries.FirstOrDefault(e =>
                    string.Equals(e.FullName, "manifest.xml", StringComparison.OrdinalIgnoreCase));

                if (nested != null)
                {
                    diagnostics.Add(Diag(path, relative, ModDiagnosticKind.NestedManifest, ModDiagnosticSeverity.Error,
                        "manifest.xml is inside a folder in the archive; Sideloader only loads a root manifest.xml."));
                }
                else if (wrongCase != null)
                {
                    diagnostics.Add(Diag(path, relative, ModDiagnosticKind.ManifestCaseMismatch, ModDiagnosticSeverity.Error,
                        $"Found '{wrongCase.FullName}' but Sideloader requires the root entry to be named exactly 'manifest.xml' (case-sensitive)."));
                }
                else
                {
                    diagnostics.Add(Diag(path, relative, ModDiagnosticKind.MissingManifest, ModDiagnosticSeverity.Warning,
                        "Archive has no manifest.xml and will not be loaded as a zipmod."));
                }

                return null;
            }

            byte[] manifestBytes;
            using (var entryStream = entry.Open())
            using (var memory = new MemoryStream())
            {
                var buffer = new byte[8192];
                int read;
                while ((read = entryStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (memory.Length + read > MaxManifestBytes)
                        throw new InvalidDataException("manifest.xml is too large.");
                    memory.Write(buffer, 0, read);
                }
                manifestBytes = memory.ToArray();
            }

            XDocument document;
            using (var stream = new MemoryStream(manifestBytes))
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings
                   {
                       DtdProcessing = DtdProcessing.Prohibit,
                       XmlResolver = null,
                       IgnoreComments = true,
                       IgnoreWhitespace = true,
                       MaxCharactersInDocument = 2_000_000
                   }))
            {
                document = XDocument.Load(reader);
            }

            var rootElement = document.Root;
            if (rootElement == null)
            {
                diagnostics.Add(Diag(path, relative, ModDiagnosticKind.InvalidManifest, ModDiagnosticSeverity.Error,
                    "manifest.xml has no root element."));
                return null;
            }

            warnings = new List<string>();
            if (!string.Equals(rootElement.Name.LocalName, "manifest", StringComparison.Ordinal))
                warnings.Add($"Manifest root element is '{rootElement.Name.LocalName}' instead of 'manifest'.");

            var schemaVer = rootElement.Attributes().FirstOrDefault(a => a.Name.LocalName == "schema-ver")?.Value;
            if (!string.Equals(schemaVer, "1", StringComparison.Ordinal))
            {
                AddSchemaWarning(warnings, diagnostics, path, relative, schemaVer);
            }

            guid = ChildValue(rootElement, "guid")?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(guid))
            {
                diagnostics.Add(Diag(path, relative, ModDiagnosticKind.MissingGuid, ModDiagnosticSeverity.Error,
                    "manifest.xml is missing the required <guid> element."));
                return null;
            }

            name = ChildValue(rootElement, "name")?.Trim();
            version = ChildValue(rootElement, "version")?.Trim();
            author = ChildValue(rootElement, "author")?.Trim();
            website = ChildValue(rootElement, "website")?.Trim();
            description = ChildValue(rootElement, "description")?.Trim();

            games = rootElement.Elements()
                .Where(e => e.Name.LocalName == "game")
                .Select(e => e.Value.Trim())
                .Where(v => v.Length > 0)
                .ToList();

            migrations = ParseMigrations(rootElement, guid, warnings);
            materialEditorShaderNames = ParseMaterialEditorShaderNames(rootElement);
            (uncensorSelectorIds, uncensorSelectorMigrations) = ParseUncensorSelectorDefinitions(rootElement);
            isUncensorSelectorBase =
                string.Equals(guid, "KK_UncensorSelector.Base", StringComparison.OrdinalIgnoreCase) ||
                (uncensorSelectorMigrations.Count > 0 && uncensorSelectorIds.Count == 0);

            // Surface schema warnings and migration warnings that were collected above as diagnostics too.
            foreach (var warning in warnings)
            {
                if (warning.StartsWith("Could not parse a migration", StringComparison.Ordinal))
                {
                    diagnostics.Add(new ModDiagnostic
                    {
                        FilePath = path,
                        RelativePath = relative,
                        Kind = ModDiagnosticKind.InvalidMigration,
                        Severity = ModDiagnosticSeverity.Warning,
                        Message = warning,
                        ModGuid = guid
                    });
                }
            }

            return new ModInfo
            {
                Guid = guid,
                Name = name,
                Version = version,
                Author = author,
                Website = website,
                Description = description,
                Games = games,
                Migrations = migrations,
                MaterialEditorShaderNames = materialEditorShaderNames,
                UncensorSelectorIds = uncensorSelectorIds,
                UncensorSelectorMigrations = uncensorSelectorMigrations,
                IsUncensorSelectorBase = isUncensorSelectorBase,
                FilePath = path,
                RelativePath = relative,
                FileSizeBytes = fileInfo.Length,
                LastWriteTimeUtc = fileInfo.LastWriteTimeUtc,
                IsDisabled = disabled,
                IsActive = false,
                Warnings = warnings
            };
        }
        catch (InvalidDataException ex)
        {
            diagnostics.Add(Diag(path, relative, ModDiagnosticKind.InvalidArchive, ModDiagnosticSeverity.Error,
                $"Not a valid ZIP/ZIPMOD archive: {ex.Message}"));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            diagnostics.Add(Diag(path, relative, ModDiagnosticKind.InvalidManifest, ModDiagnosticSeverity.Error,
                $"Could not read mod archive: {ex.Message}"));
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            diagnostics.Add(Diag(path, relative, ModDiagnosticKind.Other, ModDiagnosticSeverity.Error,
                $"Could not read mod archive: {ex.Message}"));
            return null;
        }
    }

    private static void AddSchemaWarning(List<string> warnings, List<ModDiagnostic> diagnostics, string path, string relative, string? schemaVer)
    {
        var message = $"Manifest schema-ver is '{schemaVer ?? "(missing)"}' but Sideloader expects '1'; the game may reject this mod.";
        warnings.Add(message);
        diagnostics.Add(new ModDiagnostic
        {
            FilePath = path,
            RelativePath = relative,
            Kind = ModDiagnosticKind.SchemaVersion,
            Severity = ModDiagnosticSeverity.Warning,
            Message = message
        });
    }

    private static List<ModMigration> ParseMigrations(XElement root, string modGuid, List<string> warnings)
    {
        var migrations = new List<ModMigration>();
        var migrationInfo = root.Elements().FirstOrDefault(e => e.Name.LocalName == "migrationInfo");
        if (migrationInfo == null)
            return migrations;

        foreach (var info in migrationInfo.Elements().Where(e => e.Name.LocalName == "info"))
        {
            try
            {
                var typeText = AttributeValue(info, "migrationType");
                var type = MigrationType.Migrate;
                if (!string.IsNullOrWhiteSpace(typeText))
                {
                    if (!Enum.TryParse(typeText.Trim(), ignoreCase: true, out type))
                    {
                        warnings.Add($"Could not parse a migration entry: unknown migrationType '{typeText}'.");
                        continue;
                    }
                }

                var guidOld = AttributeValue(info, "guidOld")?.Trim();
                if (string.IsNullOrWhiteSpace(guidOld))
                {
                    warnings.Add("Could not parse a migration entry: guidOld is missing.");
                    continue;
                }

                var guidNew = AttributeValue(info, "guidNew")?.Trim();
                if (string.IsNullOrWhiteSpace(guidNew))
                    guidNew = modGuid;

                string? category = null;
                int? idOld = null;
                int? idNew = null;

                if (type == MigrationType.Migrate)
                {
                    category = AttributeValue(info, "category")?.Trim();
                    if (string.IsNullOrWhiteSpace(category))
                    {
                        warnings.Add($"Could not parse a migration entry for '{guidOld}': category is missing.");
                        continue;
                    }

                    if (!int.TryParse(AttributeValue(info, "idOld"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedOld) ||
                        !int.TryParse(AttributeValue(info, "idNew"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedNew))
                    {
                        warnings.Add($"Could not parse a migration entry for '{guidOld}': idOld/idNew must be integers.");
                        continue;
                    }

                    idOld = parsedOld;
                    idNew = parsedNew;
                }

                migrations.Add(new ModMigration(type, guidOld, guidNew, category, idOld, idNew, modGuid));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                warnings.Add($"Could not parse a migration entry: {ex.Message}");
            }
        }

        return migrations;
    }

    private static void ResolveDuplicates(List<ModInfo> mods, List<ModDiagnostic> diagnostics)
    {
        var groups = mods
            .Where(m => !m.IsDisabled)
            .GroupBy(m => m.Guid, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var list = group.ToList();
            foreach (var mod in list)
            {
                mod.IsActive = false;
                mod.ShadowedBy = null;
            }

            if (list.Count == 0)
                continue;

            List<ModInfo> ordered;
            if (list.All(m => !string.IsNullOrWhiteSpace(m.Version)))
            {
                ordered = list
                    .OrderByDescending(m => m.Version!, new ManifestVersionComparer())
                    .ThenByDescending(m => m.RelativePath.Length)
                    .ThenBy(m => m.FilePath, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            else
            {
                ordered = list
                    .OrderByDescending(m => m.LastWriteTimeUtc)
                    .ThenBy(m => m.FilePath, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            var active = ordered[0];
            active.IsActive = true;

            foreach (var shadowed in ordered.Skip(1))
            {
                shadowed.ShadowedBy = active.FilePath;
                diagnostics.Add(new ModDiagnostic
                {
                    FilePath = shadowed.FilePath,
                    RelativePath = shadowed.RelativePath,
                    Kind = ModDiagnosticKind.Duplicate,
                    Severity = ModDiagnosticSeverity.Warning,
                    Message = $"Multiple versions/copies of '{active.Guid}' found; '{active.RelativePath}' will be loaded instead.",
                    ModGuid = active.Guid
                });
            }
        }
    }

    private static List<string> ParseMaterialEditorShaderNames(XElement root)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in root.Elements().Where(e => e.Name.LocalName == "MaterialEditor"))
        {
            foreach (var shader in section.Descendants().Where(e => e.Name.LocalName == "Shader"))
            {
                var name = AttributeValue(shader, "Name")?.Trim();
                if (!string.IsNullOrEmpty(name) && seen.Add(name))
                    names.Add(name);
            }
        }
        return names;
    }

    private static (List<UncensorSelectorId> Ids, List<UncensorSelectorMigration> Migrations) ParseUncensorSelectorDefinitions(XElement root)
    {
        var ids = new List<UncensorSelectorId>();
        var migrations = new List<UncensorSelectorMigration>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var section in root.Elements().Where(e => e.Name.LocalName == "KK_UncensorSelector"))
        {
            foreach (var entry in section.Elements())
            {
                var tag = entry.Name.LocalName;
                if (tag is "body" or "penis" or "balls")
                {
                    var id = ChildValue(entry, "guid")?.Trim();
                    if (string.IsNullOrEmpty(id))
                        continue;
                    var category = tag == "body"
                        ? UncensorSelectorCategory.Body
                        : tag == "penis"
                            ? UncensorSelectorCategory.Penis
                            : UncensorSelectorCategory.Balls;
                    if (seenIds.Add($"{category}:{id}"))
                        ids.Add(new UncensorSelectorId(category, id));
                }
                else if (tag == "migration")
                {
                    var oldGuid = ChildValue(entry, "guidUncensor")?.Trim();
                    if (string.IsNullOrEmpty(oldGuid))
                        continue;
                    migrations.Add(new UncensorSelectorMigration(
                        oldGuid,
                        TrimmedOrNull(ChildValue(entry, "guidBody")),
                        TrimmedOrNull(ChildValue(entry, "guidPenis")),
                        TrimmedOrNull(ChildValue(entry, "guidBalls"))));
                }
            }
        }

        return (ids, migrations);
    }

    private static string? TrimmedOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static string? ChildValue(XElement root, string localName) =>
        root.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value;

    private static string? AttributeValue(XElement element, string localName) =>
        element.Attributes().FirstOrDefault(a => a.Name.LocalName == localName)?.Value;

    private static ModDiagnostic Diag(string path, string relative, ModDiagnosticKind kind, ModDiagnosticSeverity severity, string message) =>
        new()
        {
            FilePath = path,
            RelativePath = relative,
            Kind = kind,
            Severity = severity,
            Message = message
        };
}
