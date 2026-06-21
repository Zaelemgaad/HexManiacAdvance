using HavenSoft.HexManiac.Core.Models;
using HavenSoft.HexManiac.Core.Models.Map;
using HavenSoft.HexManiac.Core.Models.Runs;
using HavenSoft.HexManiac.Core.ViewModels.Map;
using HexManiac.Core.Models.Runs.Sprites;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace HavenSoft.HexManiac.Core.ViewModels.QuickEditItems {
   public class ImportMapBundle : IQuickEditItem {
      private enum MapImportMode {
         Full,
         BlocksAndSize,
         BlocksOnly,
         ConnectionsOnly,
      }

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

      public string Name => "Import Map Bundle";

      public string Description => "Bulk-import map bundle data exported by HMA back into the current ROM. " +
         "This first pass supports blockmaps, map sizes, name indexes, and connections.";

      public string WikiLink => string.Empty;

      public event EventHandler CanRunChanged;

      public ImportMapBundle(IFileSystem fileSystem) => this.fileSystem = fileSystem;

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

         var mode = fileSystem.ShowOptions(
            "Import Map Bundle",
            "Which map data should be imported from this folder?",
            null,
            new VisualOption {
               Index = 0,
               Option = "Blocks + Size + Connections",
               ShortDescription = "Recommended",
               Description = "Imports blockmap cells, resizes maps from the exported width/height, restores the map name index, and replaces connection rows."
            },
            new VisualOption {
               Index = 1,
               Option = "Blocks + Size",
               ShortDescription = "Layout only",
               Description = "Imports blockmap cells and resizes maps, but leaves connections alone."
            },
            new VisualOption {
               Index = 2,
               Option = "Blocks Only",
               ShortDescription = "Cell data only",
               Description = "Imports only block values into the current map dimensions."
            },
            new VisualOption {
               Index = 3,
               Option = "Connections Only",
               ShortDescription = "Link data only",
               Description = "Replaces map connections and leaves blockmaps alone."
            });
         if (mode < 0) return Task.FromResult(ErrorInfo.NoError);

         var rows = LoadManifest(bundleRoot, manifestPath);
         if (rows.Count == 0) {
            return Task.FromResult(new ErrorInfo("No importable map rows were found in maps_manifest.csv."));
         }

         var notes = new List<string>();
         var imported = 0;
         foreach (var row in rows) {
            if (!TryImportRow(vp, row, (MapImportMode)mode, notes)) continue;
            imported += 1;
         }

         if (imported > 0) {
            vp.ChangeHistory.ChangeCompleted();
            vp.Refresh();
         }

         if (notes.Count > 0) {
            File.WriteAllLines(Path.Combine(bundleRoot, "map_import_notes.txt"), notes);
         }

         if (imported == 0) {
            return Task.FromResult(new ErrorInfo("Map bundle import did not apply any rows. See map_import_notes.txt in the selected folder for details."));
         }

         var summary = $"Imported {imported} map row(s)";
         if (notes.Count > 0) summary += $" with {notes.Count} note(s).";
         else summary += ".";
         vp.RaiseMessage(summary);
         return Task.FromResult(ErrorInfo.NoError);
      }

      public void TabChanged() => CanRunChanged?.Invoke(this, EventArgs.Empty);

      private static bool TryImportRow(ViewPort vp, MapManifestRow row, MapImportMode mode, List<string> notes) {
         var map = BlockMapViewModel.GetMapModel(vp.Model, row.Bank, row.Map, () => vp.ChangeHistory.CurrentChange);
         if (map == null) {
            notes.Add($"Skipped {row.Bank}.{row.Map} ({row.DisplayName}) because that map was not present in the current ROM.");
            return false;
         }

         var importedAnything = false;
         var layout = map.GetSubTable(Format.Layout)?[0];
         if (layout == null) {
            notes.Add($"Skipped {row.Bank}.{row.Map} ({row.DisplayName}) because its layout was not readable.");
            return false;
         }

         if (mode is MapImportMode.Full or MapImportMode.BlocksAndSize or MapImportMode.BlocksOnly) {
            if (string.IsNullOrWhiteSpace(row.CellsCsvPath) || !File.Exists(row.CellsCsvPath)) {
               notes.Add($"Skipped block import for {row.Bank}.{row.Map} ({row.DisplayName}) because the cells CSV was missing.");
            } else if (TryImportCells(vp, map, layout, row, mode, notes)) {
               importedAnything = true;
            }
         }

         if (mode is MapImportMode.Full or MapImportMode.ConnectionsOnly) {
            if (string.IsNullOrWhiteSpace(row.ConnectionsCsvPath) || !File.Exists(row.ConnectionsCsvPath)) {
               notes.Add($"Skipped connection import for {row.Bank}.{row.Map} ({row.DisplayName}) because the connections CSV was missing.");
            } else if (TryImportConnections(vp, map, row, notes)) {
               importedAnything = true;
            }
         }

         if (mode == MapImportMode.Full && row.NameIndex is int nameIndex) {
            try {
               new MapModel(map, row.Bank, row.Map).NameIndex = nameIndex;
               importedAnything = true;
            } catch (Exception ex) {
               notes.Add($"Skipped name index import for {row.Bank}.{row.Map} ({row.DisplayName}): {ex.Message}");
            }
         }

         return importedAnything;
      }

      private static bool TryImportCells(ViewPort vp, ModelArrayElement map, ModelArrayElement layout, MapManifestRow row, MapImportMode mode, List<string> notes) {
         var blockmapAddress = layout.GetAddress(Format.BlockMap);
         if (blockmapAddress < 0) {
            notes.Add($"Skipped block import for {row.Bank}.{row.Map} ({row.DisplayName}) because the blockmap pointer was invalid.");
            return false;
         }

         var run = vp.Model.GetNextRun(blockmapAddress) as BlockmapRun;
         if (run == null) {
            notes.Add($"Skipped block import for {row.Bank}.{row.Map} ({row.DisplayName}) because the blockmap run was not readable.");
            return false;
         }

         if (mode != MapImportMode.BlocksOnly && (run.BlockWidth != row.Width || run.BlockHeight != row.Height)) {
            var borderWidth = layout.HasField("borderwidth") ? layout.GetValue("borderwidth") : 2;
            var borderHeight = layout.HasField("borderheight") ? layout.GetValue("borderheight") : 2;
            var widthDelta = row.Width - run.BlockWidth;
            var heightDelta = row.Height - run.BlockHeight;

            if (widthDelta != 0) {
               run = run.TryChangeSize(() => vp.ChangeHistory.CurrentChange, MapDirection.Right, widthDelta, borderWidth, borderHeight);
               if (run == null) {
                  notes.Add($"Skipped block import for {row.Bank}.{row.Map} ({row.DisplayName}) because width resize to {row.Width} failed.");
                  return false;
               }
            }

            if (heightDelta != 0) {
               run = run.TryChangeSize(() => vp.ChangeHistory.CurrentChange, MapDirection.Down, heightDelta, borderWidth, borderHeight);
               if (run == null) {
                  notes.Add($"Skipped block import for {row.Bank}.{row.Map} ({row.DisplayName}) because height resize to {row.Height} failed.");
                  return false;
               }
            }

            layout = map.GetSubTable(Format.Layout)?[0];
            blockmapAddress = layout?.GetAddress(Format.BlockMap) ?? blockmapAddress;
         }

         var cells = LoadCells(row.CellsCsvPath);
         for (int i = 0; i < cells.Count; i++) {
            var cell = cells[i];
            if (cell.X < 0 || cell.Y < 0 || cell.X >= row.Width || cell.Y >= row.Height) continue;
            var address = blockmapAddress + ((cell.Y * row.Width) + cell.X) * 2;
            vp.Model.WriteMultiByteValue(address, 2, vp.ChangeHistory.CurrentChange, cell.RawBlock);
         }

         return true;
      }

      private static bool TryImportConnections(ViewPort vp, ModelArrayElement map, MapManifestRow row, List<string> notes) {
         var connections = LoadConnections(row.ConnectionsCsvPath);
         var outer = map.GetSubTable(Format.Connections)?[0];
         if (outer == null) {
            notes.Add($"Skipped connection import for {row.Bank}.{row.Map} ({row.DisplayName}) because the connections header was not readable.");
            return false;
         }

         ITableRun tableRun = outer.GetSubTable(Format.Connections)?.Run;
         if (tableRun == null && connections.Count > 0) {
            var start = CreateEmptyConnectionTable(vp.Model, vp.ChangeHistory.CurrentChange);
            outer.SetAddress(Format.Connections, start);
            tableRun = outer.GetSubTable(Format.Connections)?.Run;
         }

         if (tableRun != null && connections.Count > 0) {
            var delta = connections.Count - tableRun.ElementCount;
            if (delta != 0) {
               tableRun = tableRun.Append(vp.ChangeHistory.CurrentChange, delta);
               vp.Model.ObserveRunWritten(vp.ChangeHistory.CurrentChange, tableRun);
            }
         }

         outer.SetValue("count", connections.Count);
         if (connections.Count == 0 || tableRun == null) return true;

         var table = new ModelTable(vp.Model, tableRun.Start, () => vp.ChangeHistory.CurrentChange, tableRun);
         for (int i = 0; i < connections.Count; i++) {
            var rowData = connections[i];
            var connection = table[i];
            connection.SetValue("direction", (int)rowData.Direction);
            connection.SetValue("offset", rowData.Offset);
            connection.SetValue("mapGroup", rowData.MapGroup);
            connection.SetValue("mapNum", rowData.MapNum);
            connection.SetValue("unused", rowData.Unused);
         }

         return true;
      }

      private static int CreateEmptyConnectionTable(IDataModel model, ModelDelta token) {
         var connectionStart = model.FindFreeSpace(model.FreeSpaceStart, 8);
         token.ChangeData(model, connectionStart, new byte[8]);
         var run = new TableStreamRun(model, connectionStart, SortedSpan<int>.None, $"[{ConnectionInfo.ConnectionTableContent}]", null, new FixedLengthStreamStrategy(1));
         model.ObserveRunWritten(token, run);
         return connectionStart;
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
