using HavenSoft.HexManiac.Core.Models;
using HavenSoft.HexManiac.Core.Models.Map;
using HavenSoft.HexManiac.Core.Models.Runs;
using HavenSoft.HexManiac.Core.Models.Runs.Sprites;
using HavenSoft.HexManiac.Core.ViewModels.Map;
using HexManiac.Core.Models.Runs.Sprites;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace HavenSoft.HexManiac.Core.ViewModels.QuickEditItems {
   public class MapTilesetBundleTool : IQuickEditItem {
      private const string ManifestName = "tilesets_manifest.csv";
      private const string NotesName = "tileset_compare_notes.txt";
      private const string ImportNotesName = "tileset_import_notes.txt";
      private const string PrimaryRole = "primary";
      private const string SecondaryRole = "secondary";

      private readonly IFileSystem fileSystem;

      private record TilesetAsset(
         int Bank,
         int Map,
         string DisplayName,
         string Role,
         int BlocksetAddress,
         bool IsCompressed,
         bool IsSecondary,
         int TilesetAddress,
         int PaletteAddress,
         int BlocksAddress,
         int AttributesAddress,
         int TileCount,
         int MaxTileCount,
         int BlockCount,
         int MaxBlockCount,
         int AttributeSize,
         byte[] TilesetBytes,
         byte[] PaletteBytes,
         byte[] BlocksBytes,
         byte[] AttributeBytes
      );

      private record TilesetManifestRow(
         int Bank,
         int Map,
         string DisplayName,
         string Role,
         int BlocksetAddress,
         bool IsCompressed,
         bool IsSecondary,
         int TilesetAddress,
         int PaletteAddress,
         int BlocksAddress,
         int AttributesAddress,
         int TileCount,
         int MaxTileCount,
         int BlockCount,
         int MaxBlockCount,
         int AttributeSize,
         string TilesetBin,
         int TilesetLength,
         string TilesetSha256,
         string PaletteBin,
         int PaletteLength,
         string PaletteSha256,
         string BlocksBin,
         int BlocksLength,
         string BlocksSha256,
         string AttributesBin,
         int AttributesLength,
         string AttributesSha256
      );

      public string Name => "Map Tileset Bundle";

      public string Description => "Export, compare, or exact-size import map blockset tilesets, palettes, block visuals, and block attributes.";

      public string WikiLink => string.Empty;

      public event EventHandler CanRunChanged;

      public MapTilesetBundleTool(IFileSystem fileSystem) => this.fileSystem = fileSystem;

      public bool CanRun(IViewPort viewPort) => viewPort is ViewPort;

      public Task<ErrorInfo> Run(IViewPort viewPort) {
         if (viewPort is not ViewPort vp) return Task.FromResult(new ErrorInfo("Selected tab is expected to be a ROM data tab."));

         var mode = fileSystem.ShowOptions(
            "Map Tileset Bundle",
            "What should HMA do with map tileset bundle data?",
            null,
            new VisualOption {
               Index = 0,
               Option = "Export",
               ShortDescription = "Create bundle",
               Description = "Exports every readable map primary/secondary blockset as raw tileset, palette, block, and attribute files with a manifest."
            },
            new VisualOption {
               Index = 1,
               Option = "Compare",
               ShortDescription = "Report fit",
               Description = "Compares a selected tilesets_manifest.csv bundle against this ROM and writes a report showing exact matches, safe exact-size differences, and unsafe mismatches."
            },
            new VisualOption {
               Index = 2,
               Option = "Import Exact-Size",
               ShortDescription = "No repointing",
               Description = "Overwrites matching map blockset components only when compression mode and byte sizes already match. Use Compare first."
            });
         if (mode < 0) return Task.FromResult(ErrorInfo.NoError);

         return mode switch {
            0 => Export(vp),
            1 => Compare(vp),
            2 => ImportExactSize(vp),
            _ => Task.FromResult(ErrorInfo.NoError),
         };
      }

      public void TabChanged() => CanRunChanged?.Invoke(this, EventArgs.Empty);

      private Task<ErrorInfo> Export(ViewPort vp) {
         var baseFolder = fileSystem.OpenFolder();
         if (string.IsNullOrWhiteSpace(baseFolder)) return Task.FromResult(ErrorInfo.NoError);

         var romName = Path.GetFileNameWithoutExtension(vp.FileName);
         var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
         var exportRoot = Path.Combine(baseFolder, $"{ExportRomBundle.SanitizeName(romName)}_map_tilesets_{timestamp}");
         var tilesetFolder = Path.Combine(exportRoot, "data", "maps", "tilesets");
         Directory.CreateDirectory(tilesetFolder);

         var rows = new List<TilesetManifestRow>();
         var notes = new List<string>();
         var writtenAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
         foreach (var map in EnumerateMaps(vp.Model)) {
            ExportMapRole(vp.Model, exportRoot, tilesetFolder, map, PrimaryRole, rows, notes, writtenAssets);
            ExportMapRole(vp.Model, exportRoot, tilesetFolder, map, SecondaryRole, rows, notes, writtenAssets);
         }

         WriteRomInfo(vp, exportRoot);
         WriteManifest(exportRoot, rows);
         if (notes.Count > 0) File.WriteAllLines(Path.Combine(exportRoot, "tileset_export_notes.txt"), notes);

         vp.RaiseMessage($"Exported {rows.Count} map tileset row(s) to {exportRoot}.");
         return Task.FromResult(ErrorInfo.NoError);
      }

      private Task<ErrorInfo> Compare(ViewPort vp) {
         var selectedFolder = fileSystem.OpenFolder();
         if (string.IsNullOrWhiteSpace(selectedFolder)) return Task.FromResult(ErrorInfo.NoError);

         var bundleRoot = FindBundleRoot(selectedFolder);
         var manifestPath = Path.Combine(bundleRoot, ManifestName);
         if (!File.Exists(manifestPath)) {
            return Task.FromResult(new ErrorInfo($"No {ManifestName} was found. Pick a map tileset bundle root or one of its subfolders."));
         }

         var rows = LoadManifest(bundleRoot, manifestPath);
         if (rows.Count == 0) return Task.FromResult(new ErrorInfo($"No importable rows were found in {ManifestName}."));

         var notes = new List<string> {
            $"Compared bundle: {bundleRoot}",
            $"Target game code: {vp.Model.GetGameCode()}",
            $"Target ROM: {Path.GetFileName(vp.FileName)}",
            string.Empty,
         };

         var exact = 0;
         var safeDifferent = 0;
         var unsafeCount = 0;
         var missing = 0;
         foreach (var row in rows) {
            var status = CompareRow(vp.Model, row, notes);
            switch (status) {
               case CompareStatus.Exact:
                  exact += 1;
                  break;
               case CompareStatus.SafeDifferent:
                  safeDifferent += 1;
                  break;
               case CompareStatus.Unsafe:
                  unsafeCount += 1;
                  break;
               case CompareStatus.Missing:
                  missing += 1;
                  break;
            }
         }

         notes.Insert(3, $"Summary: exact={exact}, exact_size_different={safeDifferent}, unsafe={unsafeCount}, missing={missing}, total={rows.Count}");
         File.WriteAllLines(Path.Combine(bundleRoot, NotesName), notes);
         vp.RaiseMessage($"Tileset compare complete: {exact} exact, {safeDifferent} exact-size different, {unsafeCount} unsafe, {missing} missing. See {NotesName}.");
         return Task.FromResult(ErrorInfo.NoError);
      }

      private Task<ErrorInfo> ImportExactSize(ViewPort vp) {
         var selectedFolder = fileSystem.OpenFolder();
         if (string.IsNullOrWhiteSpace(selectedFolder)) return Task.FromResult(ErrorInfo.NoError);

         var bundleRoot = FindBundleRoot(selectedFolder);
         var manifestPath = Path.Combine(bundleRoot, ManifestName);
         if (!File.Exists(manifestPath)) {
            return Task.FromResult(new ErrorInfo($"No {ManifestName} was found. Pick a map tileset bundle root or one of its subfolders."));
         }

         var rows = LoadManifest(bundleRoot, manifestPath);
         if (rows.Count == 0) return Task.FromResult(new ErrorInfo($"No importable rows were found in {ManifestName}."));

         var notes = new List<string>();
         var importedRows = 0;
         var changedComponents = 0;
         foreach (var row in rows) {
            var changed = ImportRowExactSize(vp, row, notes);
            if (changed < 0) continue;
            importedRows += 1;
            changedComponents += changed;
         }

         if (notes.Count > 0) File.WriteAllLines(Path.Combine(bundleRoot, ImportNotesName), notes);
         if (changedComponents > 0) {
            vp.ChangeHistory.ChangeCompleted();
            vp.Refresh();
         }

         if (importedRows == 0) {
            return Task.FromResult(new ErrorInfo($"Tileset import did not apply any rows. See {ImportNotesName} in the selected folder for details."));
         }

         vp.RaiseMessage($"Imported {changedComponents} exact-size map tileset component(s) across {importedRows} row(s).");
         return Task.FromResult(ErrorInfo.NoError);
      }

      private static void ExportMapRole(IDataModel model, string exportRoot, string tilesetFolder, MapModel map, string role, List<TilesetManifestRow> rows, List<string> notes, HashSet<string> writtenAssets) {
         if (!TryCreateAsset(model, map, role, out var asset, out var note)) {
            notes.Add(note);
            return;
         }

         var baseName = $"blockset_{asset.BlocksetAddress:X6}_{role}";
         var tilesetPath = Path.Combine(tilesetFolder, $"{baseName}_tileset.bin");
         var palettePath = Path.Combine(tilesetFolder, $"{baseName}_palette.bin");
         var blocksPath = Path.Combine(tilesetFolder, $"{baseName}_blocks.bin");
         var attributesPath = Path.Combine(tilesetFolder, $"{baseName}_attributes.bin");

         WriteAssetFile(tilesetPath, asset.TilesetBytes, writtenAssets);
         WriteAssetFile(palettePath, asset.PaletteBytes, writtenAssets);
         WriteAssetFile(blocksPath, asset.BlocksBytes, writtenAssets);
         WriteAssetFile(attributesPath, asset.AttributeBytes, writtenAssets);

         rows.Add(new TilesetManifestRow(
            asset.Bank,
            asset.Map,
            asset.DisplayName,
            asset.Role,
            asset.BlocksetAddress,
            asset.IsCompressed,
            asset.IsSecondary,
            asset.TilesetAddress,
            asset.PaletteAddress,
            asset.BlocksAddress,
            asset.AttributesAddress,
            asset.TileCount,
            asset.MaxTileCount,
            asset.BlockCount,
            asset.MaxBlockCount,
            asset.AttributeSize,
            ExportRomBundle.RelativePath(exportRoot, tilesetPath),
            asset.TilesetBytes.Length,
            Hash(asset.TilesetBytes),
            ExportRomBundle.RelativePath(exportRoot, palettePath),
            asset.PaletteBytes.Length,
            Hash(asset.PaletteBytes),
            ExportRomBundle.RelativePath(exportRoot, blocksPath),
            asset.BlocksBytes.Length,
            Hash(asset.BlocksBytes),
            ExportRomBundle.RelativePath(exportRoot, attributesPath),
            asset.AttributeBytes.Length,
            Hash(asset.AttributeBytes)
         ));
      }

      private static CompareStatus CompareRow(IDataModel model, TilesetManifestRow row, List<string> notes) {
         var map = BlockMapViewModel.GetMapModel(model, row.Bank, row.Map, null);
         if (map == null) {
            notes.Add($"MISSING {Label(row)}: target map does not exist.");
            return CompareStatus.Missing;
         }

         if (!TryCreateAsset(model, new MapModel(map, row.Bank, row.Map), row.Role, out var target, out var note)) {
            notes.Add($"MISSING {Label(row)}: {note}");
            return CompareStatus.Missing;
         }

         var comparisons = BuildComponentComparisons(row, target);
         var compressionMatches = row.IsCompressed == target.IsCompressed;
         var allHashesMatch = comparisons.All(compare => compare.SourceHash.Equals(compare.TargetHash, StringComparison.OrdinalIgnoreCase));
         var allSizesMatch = comparisons.All(compare => compare.SourceLength == compare.TargetLength);

         if (compressionMatches && allHashesMatch) {
            notes.Add($"MATCH {Label(row)}.");
            return CompareStatus.Exact;
         }

         if (compressionMatches && allSizesMatch) {
            notes.Add($"EXACT_SIZE_DIFFERENT {Label(row)}: import can overwrite without repointing.");
            AddComponentNotes(notes, comparisons);
            return CompareStatus.SafeDifferent;
         }

         notes.Add($"UNSAFE {Label(row)}: compression_match={compressionMatches}, size_match={allSizesMatch}.");
         AddComponentNotes(notes, comparisons);
         return CompareStatus.Unsafe;
      }

      private static int ImportRowExactSize(ViewPort vp, TilesetManifestRow row, List<string> notes) {
         var map = BlockMapViewModel.GetMapModel(vp.Model, row.Bank, row.Map, () => vp.ChangeHistory.CurrentChange);
         if (map == null) {
            notes.Add($"Skipped {Label(row)} because the target map does not exist.");
            return -1;
         }

         if (!TryCreateAsset(vp.Model, new MapModel(map, row.Bank, row.Map), row.Role, out var target, out var note)) {
            notes.Add($"Skipped {Label(row)}: {note}");
            return -1;
         }

         if (row.IsCompressed != target.IsCompressed) {
            notes.Add($"Skipped {Label(row)} because the target compression mode does not match the bundle.");
            return -1;
         }

         var components = new[] {
            new ImportComponentSpec("tileset", row.TilesetBin, row.TilesetLength, target.TilesetBytes.Length, target.TilesetAddress),
            new ImportComponentSpec("palette", row.PaletteBin, row.PaletteLength, target.PaletteBytes.Length, target.PaletteAddress),
            new ImportComponentSpec("blocks", row.BlocksBin, row.BlocksLength, target.BlocksBytes.Length, target.BlocksAddress),
            new ImportComponentSpec("attributes", row.AttributesBin, row.AttributesLength, target.AttributeBytes.Length, target.AttributesAddress),
         };

         foreach (var component in components) {
            if (!File.Exists(component.FileName)) {
               notes.Add($"Skipped {Label(row)} because {component.Name} file {Path.GetFileName(component.FileName)} was missing.");
               return -1;
            }

            var length = new FileInfo(component.FileName).Length;
            if (length != component.SourceLength || length != component.TargetLength) {
               notes.Add($"Skipped {Label(row)} because {component.Name} source length {length} and target length {component.TargetLength} do not match.");
               return -1;
            }

            if (!IsValidRange(vp.Model, component.TargetAddress, component.TargetLength)) {
               notes.Add($"Skipped {Label(row)} because {component.Name} target address {component.TargetAddress:X6} was outside the ROM.");
               return -1;
            }
         }

         var changed = 0;
         foreach (var component in components) {
            var bytes = File.ReadAllBytes(component.FileName);
            var currentHash = Hash(ReadBytes(vp.Model, component.TargetAddress, bytes.Length));
            if (currentHash.Equals(Hash(bytes), StringComparison.OrdinalIgnoreCase)) continue;

            vp.ChangeHistory.CurrentChange.ChangeData(vp.Model, component.TargetAddress, bytes);
            changed += 1;
         }

         return changed;
      }

      private static IEnumerable<MapModel> EnumerateMaps(IDataModel model) {
         var banks = AllMapsModel.Create(model);
         for (int bankIndex = 0; bankIndex < banks.Count; bankIndex++) {
            var bank = banks[bankIndex];
            if (bank == null) continue;
            for (int mapIndex = 0; mapIndex < bank.Count; mapIndex++) {
               var map = bank[mapIndex];
               if (map != null) yield return map;
            }
         }
      }

      private static bool TryCreateAsset(IDataModel model, MapModel map, string role, out TilesetAsset asset, out string note) {
         asset = null;
         note = string.Empty;

         var layout = map.Layout;
         var blockset = role.Equals(PrimaryRole, StringComparison.OrdinalIgnoreCase) ? layout?.PrimaryBlockset?.Element : layout?.SecondaryBlockset?.Element;
         if (blockset == null) {
            note = $"Skipped {map.Group}.{map.Map} ({SafeMapName(model, map.Group, map.Map)}) {role} because its blockset was not readable.";
            return false;
         }

         var blocksetModel = new BlocksetModel(model, blockset.Start);
         var isCompressed = blockset.GetValue("isCompressed") != 0;
         var isSecondary = blockset.GetValue("isSecondary") != 0;
         var tilesetAddress = blockset.GetAddress(Format.Tileset);
         var paletteAddress = blockset.GetAddress(Format.Palette);
         var blocksAddress = blockset.GetAddress(Format.Blocks);
         var attributesAddress = blockset.GetAddress(Format.BlockAttributes);
         var (tileCount, maxTileCount) = EstimateTileCount(model, blockset);
         var (blockCount, maxBlockCount) = EstimateBlockCount(model, blockset, role.Equals(PrimaryRole, StringComparison.OrdinalIgnoreCase));
         var attributeSize = blocksetModel.BytesPerAttribute;

         var tilesetLength = GetTilesetLength(model, blockset, tileCount, out var tilesetError);
         if (tilesetLength <= 0) {
            note = $"Skipped {map.Group}.{map.Map} ({SafeMapName(model, map.Group, map.Map)}) {role} tileset: {tilesetError}";
            return false;
         }

         var paletteLength = 0x200;
         var blocksLength = blockCount * 16;
         var attributesLength = blockCount * attributeSize;

         if (!TryReadRange(model, tilesetAddress, tilesetLength, out var tilesetBytes, out var readError)) {
            note = $"Skipped {map.Group}.{map.Map} ({SafeMapName(model, map.Group, map.Map)}) {role} tileset: {readError}";
            return false;
         }

         if (!TryReadRange(model, paletteAddress, paletteLength, out var paletteBytes, out readError)) {
            note = $"Skipped {map.Group}.{map.Map} ({SafeMapName(model, map.Group, map.Map)}) {role} palette: {readError}";
            return false;
         }

         if (!TryReadRange(model, blocksAddress, blocksLength, out var blocksBytes, out readError)) {
            note = $"Skipped {map.Group}.{map.Map} ({SafeMapName(model, map.Group, map.Map)}) {role} blocks: {readError}";
            return false;
         }

         if (!TryReadRange(model, attributesAddress, attributesLength, out var attributeBytes, out readError)) {
            note = $"Skipped {map.Group}.{map.Map} ({SafeMapName(model, map.Group, map.Map)}) {role} attributes: {readError}";
            return false;
         }

         asset = new TilesetAsset(
            map.Group,
            map.Map,
            SafeMapName(model, map.Group, map.Map),
            role.ToLowerInvariant(),
            blockset.Start,
            isCompressed,
            isSecondary,
            tilesetAddress,
            paletteAddress,
            blocksAddress,
            attributesAddress,
            tileCount,
            maxTileCount,
            blockCount,
            maxBlockCount,
            attributeSize,
            tilesetBytes,
            paletteBytes,
            blocksBytes,
            attributeBytes
         );
         return true;
      }

      private static int GetTilesetLength(IDataModel model, ModelArrayElement blockset, int tileCount, out string error) {
         error = string.Empty;
         var start = blockset.GetAddress(Format.Tileset);
         if (blockset.GetValue("isCompressed") == 0) return tileCount * 0x20;
         try {
            var run = new LZRun(model, start);
            return run.Length;
         } catch (Exception ex) {
            error = ex.Message;
            return -1;
         }
      }

      private static (int currentCount, int maxCount) EstimateTileCount(IDataModel model, ModelArrayElement blockset) {
         if (blockset == null) return (0, 0);
         var maxTiles = HackMapCompatibility.GetPrimaryTilesAndBlocks(model);
         if (blockset.GetValue("isSecondary") != 0) maxTiles = 1024 - maxTiles;
         var currentTiles = maxTiles;
         var tilesetAddress = blockset.GetAddress(Format.Tileset);
         if (blockset.GetValue("isCompressed") == 0) {
            BlocksetModel.EstimateTileCount(model, ref currentTiles, tilesetAddress);
         } else {
            var run = new LZRun(model, tilesetAddress);
            currentTiles = run.DecompressedLength / 0x20;
         }
         return (currentTiles, maxTiles);
      }

      private static (int currentCount, int maxCount) EstimateBlockCount(IDataModel model, ModelArrayElement blockset, bool primaryRole) {
         if (blockset == null) return (0, 0);
         var blockCount = HackMapCompatibility.GetPrimaryTilesAndBlocks(model);
         if (!primaryRole) blockCount = 1024 - blockCount;
         var maxBlockCount = blockCount;
         var blockStart = blockset.GetAddress(Format.Blocks);
         var attributeStart = blockset.GetAddress(Format.BlockAttributes);
         BlocksetModel.EstimateBlockCount(model, ref blockCount, blockStart, attributeStart);
         return (blockCount, maxBlockCount);
      }

      private static bool TryReadRange(IDataModel model, int address, int length, out byte[] bytes, out string error) {
         bytes = Array.Empty<byte>();
         error = string.Empty;
         if (!IsValidRange(model, address, length)) {
            error = $"range {address:X6}+{length:X} was outside the ROM.";
            return false;
         }

         bytes = ReadBytes(model, address, length);
         return true;
      }

      private static byte[] ReadBytes(IDataModel model, int address, int length) {
         var bytes = new byte[length];
         Array.Copy(model.RawData, address, bytes, 0, length);
         return bytes;
      }

      private static bool IsValidRange(IDataModel model, int address, int length) =>
         address >= 0 && length >= 0 && address <= model.Count - length;

      private static void WriteAssetFile(string path, byte[] bytes, HashSet<string> writtenAssets) {
         if (!writtenAssets.Add(path)) return;
         File.WriteAllBytes(path, bytes);
      }

      private static void WriteRomInfo(ViewPort vp, string exportRoot) {
         File.WriteAllLines(Path.Combine(exportRoot, "rom-info.txt"), new[] {
            $"File: {Path.GetFileName(vp.FileName)}",
            $"GameCode: {vp.Model.GetGameCode()}",
            $"Version: {vp.Singletons.MetadataInfo.DisplayVersion}",
            $"BaseVersion: {vp.Singletons.MetadataInfo.VersionNumber}",
            $"Exported: {DateTime.Now:O}",
            "BundleType: map-tilesets",
         });
      }

      private static void WriteManifest(string exportRoot, IReadOnlyList<TilesetManifestRow> rows) {
         var lines = new List<string> {
            "bank,map,display_name,role,blockset_address,is_compressed,is_secondary,tileset_address,palette_address,blocks_address,attributes_address,tile_count,max_tile_count,block_count,max_block_count,attribute_size,tileset_bin,tileset_length,tileset_sha256,palette_bin,palette_length,palette_sha256,blocks_bin,blocks_length,blocks_sha256,attributes_bin,attributes_length,attributes_sha256",
         };

         foreach (var row in rows) lines.Add(SerializeRow(row));
         File.WriteAllLines(Path.Combine(exportRoot, ManifestName), lines);
      }

      private static string SerializeRow(TilesetManifestRow row) => string.Join(",", new[] {
         row.Bank.ToString(CultureInfo.InvariantCulture),
         row.Map.ToString(CultureInfo.InvariantCulture),
         ExportRomBundle.Csv(row.DisplayName),
         row.Role,
         row.BlocksetAddress.ToString("X6", CultureInfo.InvariantCulture),
         row.IsCompressed ? "1" : "0",
         row.IsSecondary ? "1" : "0",
         row.TilesetAddress.ToString("X6", CultureInfo.InvariantCulture),
         row.PaletteAddress.ToString("X6", CultureInfo.InvariantCulture),
         row.BlocksAddress.ToString("X6", CultureInfo.InvariantCulture),
         row.AttributesAddress.ToString("X6", CultureInfo.InvariantCulture),
         row.TileCount.ToString(CultureInfo.InvariantCulture),
         row.MaxTileCount.ToString(CultureInfo.InvariantCulture),
         row.BlockCount.ToString(CultureInfo.InvariantCulture),
         row.MaxBlockCount.ToString(CultureInfo.InvariantCulture),
         row.AttributeSize.ToString(CultureInfo.InvariantCulture),
         ExportRomBundle.Csv(row.TilesetBin),
         row.TilesetLength.ToString(CultureInfo.InvariantCulture),
         row.TilesetSha256,
         ExportRomBundle.Csv(row.PaletteBin),
         row.PaletteLength.ToString(CultureInfo.InvariantCulture),
         row.PaletteSha256,
         ExportRomBundle.Csv(row.BlocksBin),
         row.BlocksLength.ToString(CultureInfo.InvariantCulture),
         row.BlocksSha256,
         ExportRomBundle.Csv(row.AttributesBin),
         row.AttributesLength.ToString(CultureInfo.InvariantCulture),
         row.AttributesSha256,
      });

      private static List<TilesetManifestRow> LoadManifest(string bundleRoot, string manifestPath) {
         var lines = File.ReadAllLines(manifestPath);
         if (lines.Length <= 1) return new();

         var header = ParseCsvLine(lines[0]);
         var headerMap = header
            .Select((name, index) => (name, index))
            .ToDictionary(pair => pair.name, pair => pair.index, StringComparer.OrdinalIgnoreCase);

         var rows = new List<TilesetManifestRow>();
         for (int i = 1; i < lines.Length; i++) {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var cells = ParseCsvLine(lines[i]);
            if (!TryParseInt(GetCell(cells, headerMap, "bank"), out var bank)) continue;
            if (!TryParseInt(GetCell(cells, headerMap, "map"), out var map)) continue;
            var role = GetCell(cells, headerMap, "role");
            if (!role.Equals(PrimaryRole, StringComparison.OrdinalIgnoreCase) && !role.Equals(SecondaryRole, StringComparison.OrdinalIgnoreCase)) continue;

            rows.Add(new TilesetManifestRow(
               bank,
               map,
               GetCell(cells, headerMap, "display_name"),
               role.ToLowerInvariant(),
               ParseHexOrZero(GetCell(cells, headerMap, "blockset_address")),
               ParseBool(GetCell(cells, headerMap, "is_compressed")),
               ParseBool(GetCell(cells, headerMap, "is_secondary")),
               ParseHexOrZero(GetCell(cells, headerMap, "tileset_address")),
               ParseHexOrZero(GetCell(cells, headerMap, "palette_address")),
               ParseHexOrZero(GetCell(cells, headerMap, "blocks_address")),
               ParseHexOrZero(GetCell(cells, headerMap, "attributes_address")),
               ParseIntOrZero(GetCell(cells, headerMap, "tile_count")),
               ParseIntOrZero(GetCell(cells, headerMap, "max_tile_count")),
               ParseIntOrZero(GetCell(cells, headerMap, "block_count")),
               ParseIntOrZero(GetCell(cells, headerMap, "max_block_count")),
               ParseIntOrZero(GetCell(cells, headerMap, "attribute_size")),
               ResolveBundlePath(bundleRoot, GetCell(cells, headerMap, "tileset_bin")),
               ParseIntOrZero(GetCell(cells, headerMap, "tileset_length")),
               GetCell(cells, headerMap, "tileset_sha256"),
               ResolveBundlePath(bundleRoot, GetCell(cells, headerMap, "palette_bin")),
               ParseIntOrZero(GetCell(cells, headerMap, "palette_length")),
               GetCell(cells, headerMap, "palette_sha256"),
               ResolveBundlePath(bundleRoot, GetCell(cells, headerMap, "blocks_bin")),
               ParseIntOrZero(GetCell(cells, headerMap, "blocks_length")),
               GetCell(cells, headerMap, "blocks_sha256"),
               ResolveBundlePath(bundleRoot, GetCell(cells, headerMap, "attributes_bin")),
               ParseIntOrZero(GetCell(cells, headerMap, "attributes_length")),
               GetCell(cells, headerMap, "attributes_sha256")
            ));
         }

         return rows;
      }

      private static List<ComponentComparison> BuildComponentComparisons(TilesetManifestRow row, TilesetAsset target) => new() {
         BuildComponentComparison("tileset", row.TilesetBin, row.TilesetLength, row.TilesetSha256, target.TilesetBytes),
         BuildComponentComparison("palette", row.PaletteBin, row.PaletteLength, row.PaletteSha256, target.PaletteBytes),
         BuildComponentComparison("blocks", row.BlocksBin, row.BlocksLength, row.BlocksSha256, target.BlocksBytes),
         BuildComponentComparison("attributes", row.AttributesBin, row.AttributesLength, row.AttributesSha256, target.AttributeBytes),
      };

      private record ComponentComparison(string Name, int SourceLength, int TargetLength, string SourceHash, string TargetHash);

      private record ImportComponentSpec(string Name, string FileName, int SourceLength, int TargetLength, int TargetAddress);

      private static ComponentComparison BuildComponentComparison(string name, string fileName, int sourceLength, string sourceHash, byte[] targetBytes) {
         var targetHash = Hash(targetBytes);
         if (!File.Exists(fileName)) return new(name, -1, targetBytes.Length, sourceHash, targetHash);
         var bytes = File.ReadAllBytes(fileName);
         return new(name, bytes.Length == sourceLength ? sourceLength : bytes.Length, targetBytes.Length, Hash(bytes), targetHash);
      }

      private static void AddComponentNotes(List<string> notes, IReadOnlyList<ComponentComparison> comparisons) {
         foreach (var comparison in comparisons) {
            var hashMatch = comparison.SourceHash.Equals(comparison.TargetHash, StringComparison.OrdinalIgnoreCase);
            var sizeMatch = comparison.SourceLength == comparison.TargetLength;
            notes.Add($"  {comparison.Name}: size {comparison.SourceLength}->{comparison.TargetLength} match={sizeMatch}; hash_match={hashMatch}");
         }
      }

      private static string FindBundleRoot(string selectedFolder) {
         var current = Path.GetFullPath(selectedFolder);
         for (int i = 0; i < 6 && !string.IsNullOrWhiteSpace(current); i++) {
            if (File.Exists(Path.Combine(current, ManifestName))) return current;
            var parent = Directory.GetParent(current);
            if (parent == null) break;
            current = parent.FullName;
         }

         return Path.GetFullPath(selectedFolder);
      }

      private static string SafeMapName(IDataModel model, int bank, int map) {
         try {
            return BlockMapViewModel.MapIDToText(model, bank, map);
         } catch {
            return $"{bank}-{map}";
         }
      }

      private static string Label(TilesetManifestRow row) => $"{row.Bank}.{row.Map} {row.DisplayName} {row.Role}";

      private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

      private static List<string> ParseCsvLine(string line) {
         var cells = new List<string>();
         var current = string.Empty;
         var inQuotes = false;
         for (int i = 0; i < line.Length; i++) {
            var ch = line[i];
            if (ch == '"') {
               if (inQuotes && i + 1 < line.Length && line[i + 1] == '"') {
                  current += '"';
                  i += 1;
               } else {
                  inQuotes = !inQuotes;
               }
            } else if (ch == ',' && !inQuotes) {
               cells.Add(current);
               current = string.Empty;
            } else {
               current += ch;
            }
         }
         cells.Add(current);
         return cells;
      }

      private static string GetCell(IReadOnlyList<string> cells, IReadOnlyDictionary<string, int> headerMap, string column) {
         if (!headerMap.TryGetValue(column, out var index)) return string.Empty;
         if (index < 0 || index >= cells.Count) return string.Empty;
         return cells[index];
      }

      private static string ResolveBundlePath(string bundleRoot, string relativePath) {
         if (string.IsNullOrWhiteSpace(relativePath)) return string.Empty;
         return Path.Combine(bundleRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
      }

      private static bool TryParseInt(string value, out int result) =>
         int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);

      private static int ParseIntOrZero(string value) => TryParseInt(value, out var result) ? result : 0;

      private static int ParseHexOrZero(string value) =>
         int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var result) ? result : 0;

      private static bool ParseBool(string value) => value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);

      private enum CompareStatus {
         Exact,
         SafeDifferent,
         Unsafe,
         Missing,
      }
   }
}
