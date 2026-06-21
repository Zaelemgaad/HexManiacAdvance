using HavenSoft.HexManiac.Core.Models;
using HavenSoft.HexManiac.Core.Models.Map;
using HavenSoft.HexManiac.Core.Models.Runs;
using HavenSoft.HexManiac.Core.ViewModels.DataFormats;
using HavenSoft.HexManiac.Core.ViewModels.Map;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace HavenSoft.HexManiac.Core.ViewModels.QuickEditItems {
   public class CloneMapBankFromBundle : IQuickEditItem {
      private record MapManifestRow(
         int Bank,
         int Map,
         string DisplayName,
         int? NameIndex,
         int Width,
         int Height,
         string CellsCsvPath,
         string ConnectionsCsvPath
      );

      private record CellRow(int X, int Y, int RawBlock);
      private record ConnectionRow(MapDirection Direction, int Offset, int MapGroup, int MapNum, int Unused);

      private readonly IFileSystem fileSystem;

      public string Name => "Clone Map Bank From Bundle";

      public string Description => "Create brand-new maps in the current ROM from an exported HMA map bundle. " +
         "This first pass clones one source bank at a time with blockmaps, sizes, and connection remapping.";

      public string WikiLink => string.Empty;

      public event EventHandler CanRunChanged;

      public CloneMapBankFromBundle(IFileSystem fileSystem) => this.fileSystem = fileSystem;

      public bool CanRun(IViewPort viewPort) => viewPort is ViewPort;

      public Task<ErrorInfo> Run(IViewPort viewPort) {
         if (viewPort is not ViewPort vp) return Task.FromResult(new ErrorInfo("Selected tab is expected to be a ROM data tab."));

         var selectedFolder = fileSystem.OpenFolder();
         if (string.IsNullOrWhiteSpace(selectedFolder)) return Task.FromResult(ErrorInfo.NoError);

         var bundleRoot = FindBundleRoot(selectedFolder);
         var manifestPath = Path.Combine(bundleRoot, "maps_manifest.csv");
         if (!File.Exists(manifestPath)) {
            return Task.FromResult(new ErrorInfo("No maps_manifest.csv was found. Pick an HMA export root or one of its maps subfolders."));
         }

         var rows = LoadManifest(bundleRoot, manifestPath);
         if (rows.Count == 0) {
            return Task.FromResult(new ErrorInfo("No importable map rows were found in maps_manifest.csv."));
         }

         var sourceBankText = fileSystem.RequestText("Clone Map Bank", "Source bank number from the selected bundle:");
         if (string.IsNullOrWhiteSpace(sourceBankText)) return Task.FromResult(ErrorInfo.NoError);
         if (!int.TryParse(sourceBankText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sourceBank)) {
            return Task.FromResult(new ErrorInfo("Source bank must be a whole number."));
         }

         var sourceRows = rows.Where(row => row.Bank == sourceBank).OrderBy(row => row.Map).ToList();
         if (sourceRows.Count == 0) {
            return Task.FromResult(new ErrorInfo($"No maps from source bank {sourceBank} were found in the selected bundle."));
         }

         var targetBankText = fileSystem.RequestText("Clone Map Bank", $"Target bank number in the current ROM. Enter {AllMapsModel.Create(vp.Model).Count} to create a new bank at the end:");
         if (string.IsNullOrWhiteSpace(targetBankText)) return Task.FromResult(ErrorInfo.NoError);
         if (!int.TryParse(targetBankText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var targetBank)) {
            return Task.FromResult(new ErrorInfo("Target bank must be a whole number."));
         }

         var allMaps = AllMapsModel.Create(vp.Model);
         if (targetBank < 0 || targetBank > allMaps.Count) {
            return Task.FromResult(new ErrorInfo($"Target bank must be between 0 and {allMaps.Count}."));
         }

         if (!TryFindTemplateMap(vp.Model, out var templateGroup, out var templateMap)) {
            return Task.FromResult(new ErrorInfo("Could not find a usable template map in the current ROM."));
         }

         var notes = new List<string>();
         var cloned = 0;
         var clonedConnections = 0;
         var mapping = new Dictionary<(int Group, int Map), (int Group, int Map)>();
         var createdMaps = new List<(MapManifestRow Source, MapModel Target)>();
         var sameGameCode = string.Equals(ReadBundleGameCode(bundleRoot), vp.Model.GetGameCode(), StringComparison.OrdinalIgnoreCase);
         var format = new Format(vp.Model);
         var repointer = new MapRepointer(format, fileSystem, vp, vp.ChangeHistory, templateGroup * 1000 + templateMap, () => { });

         foreach (var row in sourceRows) {
            if (string.IsNullOrWhiteSpace(row.CellsCsvPath) || !File.Exists(row.CellsCsvPath)) {
               notes.Add($"Skipped {row.Bank}.{row.Map} ({row.DisplayName}) because its cells CSV was missing.");
               continue;
            }

            var mapTable = repointer.AddNewMapToBank(targetBank);
            if (mapTable == null) {
               notes.Add($"Stopped cloning because target bank {targetBank} is full.");
               break;
            }

            var token = vp.ChangeHistory.CurrentChange;
            var newMap = repointer.CreateNewMap(token);
            var newMapIndex = mapTable.ElementCount - 1;

            var newLayout = repointer.CreateNewLayout(token);
            newLayout.Element.SetValue("width", row.Width);
            newLayout.Element.SetValue("height", row.Height);

            var newBorderBlock = repointer.CreateNewBorderBlock(token);
            var newBlockMap = repointer.CreateNewBlockMap(token, row.Width, row.Height);
            newLayout.Element.SetAddress(Format.BorderBlock, newBorderBlock);
            newLayout.Element.SetAddress(Format.BlockMap, newBlockMap);

            newMap.Element.SetAddress(Format.Layout, newLayout.Element.Start);
            BlockMapViewModel.UpdateLayoutID(vp.Model, targetBank, newMapIndex, () => vp.ChangeHistory.CurrentChange);

            if (sameGameCode && row.NameIndex is int nameIndex) {
               new MapModel(newMap.Element, targetBank, newMapIndex).NameIndex = nameIndex;
            }

            WriteCells(vp.Model, newBlockMap, row.Width, row.Height, LoadCells(row.CellsCsvPath), vp.ChangeHistory.CurrentChange);

            var targetMap = new MapModel(newMap.Element, targetBank, newMapIndex);
            mapping[(row.Bank, row.Map)] = (targetBank, newMapIndex);
            createdMaps.Add((row, targetMap));
            cloned += 1;
         }

         foreach (var created in createdMaps) {
            if (string.IsNullOrWhiteSpace(created.Source.ConnectionsCsvPath) || !File.Exists(created.Source.ConnectionsCsvPath)) continue;

            var importedCount = ImportClonedConnections(vp, created.Target, created.Source, mapping, notes);
            clonedConnections += importedCount;
         }

         if (!sameGameCode) {
            notes.Add("Source and target game codes differ, so name indexes were left alone. Raw block values were still cloned, which only makes visual sense if the target blocksets already match.");
         }

         if (notes.Count > 0) {
            File.WriteAllLines(Path.Combine(bundleRoot, "map_clone_notes.txt"), notes);
         }

         if (cloned > 0) {
            vp.ChangeHistory.ChangeCompleted();
            vp.Refresh();
            vp.RaiseMessage($"Cloned {cloned} maps into bank {targetBank}; imported {clonedConnections} connections.");
            return Task.FromResult(ErrorInfo.NoError);
         }

         return Task.FromResult(new ErrorInfo("No maps were cloned. See map_clone_notes.txt in the selected folder for details."));
      }

      public void TabChanged() => CanRunChanged?.Invoke(this, EventArgs.Empty);

      private static int ImportClonedConnections(ViewPort vp, MapModel targetMap, MapManifestRow sourceRow, IReadOnlyDictionary<(int Group, int Map), (int Group, int Map)> mapping, List<string> notes) {
         var sourceConnections = LoadConnections(sourceRow.ConnectionsCsvPath);
         var translated = new List<ConnectionRow>();
         for (int i = 0; i < sourceConnections.Count; i++) {
            var connection = sourceConnections[i];
            if (mapping.TryGetValue((connection.MapGroup, connection.MapNum), out var remapped)) {
               translated.Add(connection with { MapGroup = remapped.Group, MapNum = remapped.Map });
               continue;
            }

            if (BlockMapViewModel.GetMapModel(vp.Model, connection.MapGroup, connection.MapNum, () => vp.ChangeHistory.CurrentChange) != null) {
               translated.Add(connection);
               continue;
            }

            notes.Add($"Skipped external connection from {sourceRow.Bank}.{sourceRow.Map} ({sourceRow.DisplayName}) to {connection.MapGroup}.{connection.MapNum} because that target map does not exist in the current ROM.");
         }

         var map = BlockMapViewModel.GetMapModel(vp.Model, targetMap.Group, targetMap.Map, () => vp.ChangeHistory.CurrentChange);
         var outer = map?.GetSubTable(Format.Connections)?[0];
         if (outer == null) {
            notes.Add($"Skipped connection import for cloned map {targetMap.Group}.{targetMap.Map} because its connections header was not readable.");
            return 0;
         }

         ITableRun tableRun = outer.GetSubTable(Format.Connections)?.Run;
         if (tableRun == null && translated.Count > 0) {
            var start = CreateEmptyConnectionTable(vp.Model, vp.ChangeHistory.CurrentChange);
            outer.SetAddress(Format.Connections, start);
            tableRun = outer.GetSubTable(Format.Connections)?.Run;
         }

         if (tableRun != null && translated.Count > 0) {
            var delta = translated.Count - tableRun.ElementCount;
            if (delta != 0) {
               tableRun = tableRun.Append(vp.ChangeHistory.CurrentChange, delta);
               vp.Model.ObserveRunWritten(vp.ChangeHistory.CurrentChange, tableRun);
            }
         }

         outer.SetValue("count", translated.Count);
         if (translated.Count == 0 || tableRun == null) return 0;

         var table = new ModelTable(vp.Model, tableRun.Start, () => vp.ChangeHistory.CurrentChange, tableRun);
         for (int i = 0; i < translated.Count; i++) {
            var row = translated[i];
            var connection = table[i];
            connection.SetValue("direction", (int)row.Direction);
            connection.SetValue("offset", row.Offset);
            connection.SetValue("mapGroup", row.MapGroup);
            connection.SetValue("mapNum", row.MapNum);
            connection.SetValue("unused", row.Unused);
         }

         return translated.Count;
      }

      private static int CreateEmptyConnectionTable(IDataModel model, ModelDelta token) {
         var connectionStart = model.FindFreeSpace(model.FreeSpaceStart, 8);
         token.ChangeData(model, connectionStart, new byte[8]);
         var run = new TableStreamRun(model, connectionStart, SortedSpan<int>.None, $"[{ConnectionInfo.ConnectionTableContent}]", null, new FixedLengthStreamStrategy(1));
         model.ObserveRunWritten(token, run);
         return connectionStart;
      }

      private static void WriteCells(IDataModel model, int blockMapStart, int width, int height, IReadOnlyList<CellRow> cells, ModelDelta token) {
         for (int i = 0; i < cells.Count; i++) {
            var cell = cells[i];
            if (cell.X < 0 || cell.Y < 0 || cell.X >= width || cell.Y >= height) continue;
            var address = blockMapStart + ((cell.Y * width) + cell.X) * 2;
            model.WriteMultiByteValue(address, 2, token, cell.RawBlock);
         }
      }

      private static bool TryFindTemplateMap(IDataModel model, out int group, out int map) {
         var allMaps = AllMapsModel.Create(model);
         for (int g = 0; g < allMaps.Count; g++) {
            var bank = allMaps[g];
            if (bank == null) continue;
            for (int m = 0; m < bank.Count; m++) {
               if (bank[m] == null) continue;
               group = g;
               map = m;
               return true;
            }
         }

         group = map = -1;
         return false;
      }

      private static string ReadBundleGameCode(string bundleRoot) {
         var infoPath = Path.Combine(bundleRoot, "rom-info.txt");
         if (!File.Exists(infoPath)) return string.Empty;
         foreach (var line in File.ReadAllLines(infoPath)) {
            if (!line.StartsWith("GameCode:", StringComparison.OrdinalIgnoreCase)) continue;
            return line.Substring("GameCode:".Length).Trim();
         }
         return string.Empty;
      }

      private static string FindBundleRoot(string selectedFolder) {
         var current = Path.GetFullPath(selectedFolder);
         for (int i = 0; i < 6 && !string.IsNullOrWhiteSpace(current); i++) {
            if (File.Exists(Path.Combine(current, "maps_manifest.csv"))) return current;
            var parent = Directory.GetParent(current);
            if (parent == null) break;
            current = parent.FullName;
         }

         return Path.GetFullPath(selectedFolder);
      }

      private static List<MapManifestRow> LoadManifest(string bundleRoot, string manifestPath) {
         var lines = File.ReadAllLines(manifestPath);
         if (lines.Length <= 1) return new();

         var header = ParseCsvLine(lines[0]);
         var headerMap = header
            .Select((name, index) => (name, index))
            .ToDictionary(pair => pair.name, pair => pair.index, StringComparer.OrdinalIgnoreCase);

         var results = new List<MapManifestRow>();
         for (int i = 1; i < lines.Length; i++) {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var cells = ParseCsvLine(lines[i]);
            if (!TryParseInt(GetCell(cells, headerMap, "bank"), out var bank)) continue;
            if (!TryParseInt(GetCell(cells, headerMap, "map"), out var map)) continue;
            if (!TryParseInt(GetCell(cells, headerMap, "width"), out var width)) continue;
            if (!TryParseInt(GetCell(cells, headerMap, "height"), out var height)) continue;

            var displayName = GetCell(cells, headerMap, "display_name");
            var nameIndex = TryParseNullableInt(GetCell(cells, headerMap, "name_index"));
            var cellsCsv = ResolveBundlePath(bundleRoot, GetCell(cells, headerMap, "cells_csv"));
            var connectionsCsv = ResolveBundlePath(bundleRoot, GetCell(cells, headerMap, "connections_csv"));

            results.Add(new MapManifestRow(bank, map, displayName, nameIndex, width, height, cellsCsv, connectionsCsv));
         }

         return results;
      }

      private static List<CellRow> LoadCells(string fileName) {
         var lines = File.ReadAllLines(fileName);
         if (lines.Length <= 1) return new();
         var header = ParseCsvLine(lines[0]);
         var headerMap = header
            .Select((name, index) => (name, index))
            .ToDictionary(pair => pair.name, pair => pair.index, StringComparer.OrdinalIgnoreCase);

         var results = new List<CellRow>();
         for (int i = 1; i < lines.Length; i++) {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var cells = ParseCsvLine(lines[i]);
            if (!TryParseInt(GetCell(cells, headerMap, "x"), out var x)) continue;
            if (!TryParseInt(GetCell(cells, headerMap, "y"), out var y)) continue;
            if (!TryParseHex(GetCell(cells, headerMap, "raw_block"), out var rawBlock)) continue;
            results.Add(new CellRow(x, y, rawBlock));
         }

         return results;
      }

      private static List<ConnectionRow> LoadConnections(string fileName) {
         var lines = File.ReadAllLines(fileName);
         if (lines.Length <= 1) return new();
         var header = ParseCsvLine(lines[0]);
         var headerMap = header
            .Select((name, index) => (name, index))
            .ToDictionary(pair => pair.name, pair => pair.index, StringComparer.OrdinalIgnoreCase);

         var results = new List<ConnectionRow>();
         for (int i = 1; i < lines.Length; i++) {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var cells = ParseCsvLine(lines[i]);
            if (!Enum.TryParse(GetCell(cells, headerMap, "direction"), true, out MapDirection direction)) continue;
            if (!TryParseInt(GetCell(cells, headerMap, "offset"), out var offset)) continue;
            if (!TryParseInt(GetCell(cells, headerMap, "map_group"), out var mapGroup)) continue;
            if (!TryParseInt(GetCell(cells, headerMap, "map_num"), out var mapNum)) continue;
            var unused = TryParseNullableInt(GetCell(cells, headerMap, "unused")) ?? 0;
            results.Add(new ConnectionRow(direction, offset, mapGroup, mapNum, unused));
         }

         return results;
      }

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

      private static int? TryParseNullableInt(string value) =>
         TryParseInt(value, out var result) ? result : null;

      private static bool TryParseHex(string value, out int result) =>
         int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result);
   }
}
