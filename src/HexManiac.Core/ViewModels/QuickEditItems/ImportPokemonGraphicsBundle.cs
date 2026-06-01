using HavenSoft.HexManiac.Core.Models;
using HavenSoft.HexManiac.Core.Models.Runs;
using HavenSoft.HexManiac.Core.Models.Runs.Sprites;
using HavenSoft.HexManiac.Core.ViewModels.DataFormats;
using HavenSoft.HexManiac.Core.ViewModels.Tools;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace HavenSoft.HexManiac.Core.ViewModels.QuickEditItems {
   public class ImportPokemonGraphicsBundle : IQuickEditItem {
      private static readonly string[] SupportedAnchors = new[] {
         HardcodeTablesModel.FrontSpritesTable,
         HardcodeTablesModel.BackSpritesTable,
         HardcodeTablesModel.PokeIconsTable,
      };

      private record BundleImageRow(string Anchor, int Index, int? SpriteIndex, string Variant, string PngPath, string SpriteAddress, string PaletteSource);

      private readonly IFileSystem fileSystem;

      public string Name => "Import Pokemon Graphics Bundle";

      public string Description => "Bulk-import exported Pokemon PNG folders back into the current ROM. " +
         "This is meant for round-tripping HMA export bundles so fronts, backs, and icons can come back in as a batch.";

      public string WikiLink => string.Empty;

      public event EventHandler CanRunChanged;

      public ImportPokemonGraphicsBundle(IFileSystem fileSystem) => this.fileSystem = fileSystem;

      public bool CanRun(IViewPort viewPort) => viewPort is ViewPort;

      public Task<ErrorInfo> Run(IViewPort viewPort) {
         if (viewPort is not ViewPort vp) return Task.FromResult(new ErrorInfo("Selected tab is expected to be a ROM data tab."));

         var selectedFolder = fileSystem.OpenFolder();
         if (string.IsNullOrWhiteSpace(selectedFolder)) return Task.FromResult(ErrorInfo.NoError);

         var bundleRoot = FindBundleRoot(selectedFolder);
         var assetMode = fileSystem.ShowOptions(
            "Import Pokemon Graphics Bundle",
            "Which Pokemon graphics should be imported from this folder?",
            null,
            new VisualOption {
               Index = 0,
               Option = "Fronts + Backs + Icons",
               ShortDescription = "Recommended",
               Description = "Imports all supported Pokemon graphics found in the bundle."
            },
            new VisualOption {
               Index = 1,
               Option = "Fronts + Backs",
               ShortDescription = "Battle sprites",
               Description = "Imports battle front/back sprites and their palettes."
            },
            new VisualOption {
               Index = 2,
               Option = "Icons Only",
               ShortDescription = "Party/box icons",
               Description = "Imports only Pokemon icon PNGs and their palettes."
            });
         if (assetMode < 0) return Task.FromResult(ErrorInfo.NoError);

         var importMode = fileSystem.ShowOptions(
            "Palette Handling",
            "How should HMA handle palette conflicts while doing the bulk import?",
            null,
            new VisualOption {
               Index = 0,
               Option = "Smart",
               ShortDescription = "Recommended",
               Description = "Balance new colors against the existing related sprites and palettes."
            },
            new VisualOption {
               Index = 1,
               Option = "Greedy",
               ShortDescription = "Force my PNGs",
               Description = "Prefer the imported images even if related sprites may need to move or drift."
            },
            new VisualOption {
               Index = 2,
               Option = "Cautious",
               ShortDescription = "Keep palette stable",
               Description = "Preserve existing palettes as much as possible."
            });
         if (importMode < 0) return Task.FromResult(ErrorInfo.NoError);

         var includedAnchors = GetIncludedAnchors(assetMode);
         var rows = LoadRows(bundleRoot, includedAnchors);
         if (rows.Count == 0) {
            return Task.FromResult(new ErrorInfo("No importable Pokemon PNGs were found. Pick an HMA export root or one of its Pokemon graphics folders."));
         }

         var notes = new List<string>();
         var imported = 0;
         foreach (var row in rows) {
            if (!TryImportRow(vp, row, (ImportType)importMode, notes)) continue;
            imported += 1;
         }

         if (imported > 0) {
            vp.ChangeHistory.ChangeCompleted();
            vp.Refresh();
         }

         if (notes.Count > 0) {
            File.WriteAllLines(Path.Combine(bundleRoot, "pokemon_graphics_import_notes.txt"), notes);
         }

         if (imported == 0) {
            return Task.FromResult(new ErrorInfo("Bulk import did not apply any files. See pokemon_graphics_import_notes.txt in the selected folder for details."));
         }

         var summary = $"Imported {imported} Pokemon graphics file(s)";
         if (notes.Count > 0) summary += $" with {notes.Count} note(s).";
         else summary += ".";
         vp.RaiseMessage(summary);
         return Task.FromResult(ErrorInfo.NoError);
      }

      public void TabChanged() => CanRunChanged?.Invoke(this, EventArgs.Empty);

      private static IReadOnlyList<string> GetIncludedAnchors(int assetMode) => assetMode switch {
         1 => new[] { HardcodeTablesModel.FrontSpritesTable, HardcodeTablesModel.BackSpritesTable },
         2 => new[] { HardcodeTablesModel.PokeIconsTable },
         _ => SupportedAnchors,
      };

      private static string FindBundleRoot(string selectedFolder) {
         var current = Path.GetFullPath(selectedFolder);
         for (int i = 0; i < 6 && !string.IsNullOrWhiteSpace(current); i++) {
            if (File.Exists(Path.Combine(current, "graphics_manifest.csv"))) return current;
            var parent = Directory.GetParent(current);
            if (parent == null) break;
            current = parent.FullName;
         }

         return Path.GetFullPath(selectedFolder);
      }

      private static List<BundleImageRow> LoadRows(string bundleRoot, IReadOnlyList<string> includedAnchors) {
         var manifestPath = Path.Combine(bundleRoot, "graphics_manifest.csv");
         if (File.Exists(manifestPath)) {
            var manifestRows = LoadRowsFromManifest(bundleRoot, manifestPath, includedAnchors);
            if (manifestRows.Count > 0) return manifestRows;
         }

         return LoadRowsFromFolders(bundleRoot, includedAnchors);
      }

      private static List<BundleImageRow> LoadRowsFromManifest(string bundleRoot, string manifestPath, IReadOnlyList<string> includedAnchors) {
         var lines = File.ReadAllLines(manifestPath);
         if (lines.Length <= 1) return new();
         var header = ParseCsvLine(lines[0]);
         var headerMap = header
            .Select((name, index) => (name, index))
            .ToDictionary(pair => pair.name, pair => pair.index, StringComparer.OrdinalIgnoreCase);

         if (!headerMap.ContainsKey("anchor") || !headerMap.ContainsKey("index") || !headerMap.ContainsKey("png_file")) return new();

         var results = new List<BundleImageRow>();
         for (int i = 1; i < lines.Length; i++) {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var cells = ParseCsvLine(lines[i]);
            var anchor = GetCell(cells, headerMap, "anchor");
            if (!includedAnchors.Contains(anchor)) continue;

            var relativePng = GetCell(cells, headerMap, "png_file");
            if (string.IsNullOrWhiteSpace(relativePng) || relativePng.EndsWith(".pages.png", StringComparison.OrdinalIgnoreCase)) continue;

            if (!int.TryParse(GetCell(cells, headerMap, "index"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)) continue;
            var variant = GetCell(cells, headerMap, "variant");
            var spriteAddress = GetCell(cells, headerMap, "sprite_address");
            var paletteSource = GetCell(cells, headerMap, "palette_source");
            var spriteIndex = TryParseSpriteIndex(Path.GetFileNameWithoutExtension(relativePng));
            var pngPath = Path.Combine(bundleRoot, relativePng.Replace('/', Path.DirectorySeparatorChar));
            results.Add(new BundleImageRow(anchor, index, spriteIndex, variant, pngPath, spriteAddress, paletteSource));
         }

         return results;
      }

      private static List<BundleImageRow> LoadRowsFromFolders(string bundleRoot, IReadOnlyList<string> includedAnchors) {
         var results = new List<BundleImageRow>();
         foreach (var anchor in includedAnchors) {
            var folder = GetDefaultFolder(bundleRoot, anchor);
            if (!Directory.Exists(folder)) continue;

            foreach (var pngPath in Directory.EnumerateFiles(folder, "*.png", SearchOption.TopDirectoryOnly)) {
               if (pngPath.EndsWith(".pages.png", StringComparison.OrdinalIgnoreCase)) continue;
               var fileName = Path.GetFileNameWithoutExtension(pngPath);
               if (!TryParseIndex(fileName, out var index)) continue;
               var variant = TryParseVariant(fileName);
               var spriteIndex = TryParseSpriteIndex(fileName);
               results.Add(new BundleImageRow(anchor, index, spriteIndex, variant, pngPath, string.Empty, string.Empty));
            }
         }

         return results;
      }

      private static string GetDefaultFolder(string bundleRoot, string anchor) {
         var relative = anchor switch {
            var a when a == HardcodeTablesModel.FrontSpritesTable => Path.Combine("graphics", "pokemon", "fronts", ExportRomBundle.SanitizeName(anchor)),
            var a when a == HardcodeTablesModel.BackSpritesTable => Path.Combine("graphics", "pokemon", "backs", ExportRomBundle.SanitizeName(anchor)),
            var a when a == HardcodeTablesModel.PokeIconsTable => Path.Combine("graphics", "pokemon", "icons", ExportRomBundle.SanitizeName(anchor)),
            _ => string.Empty,
         };

         return Path.Combine(bundleRoot, relative);
      }

      private static bool TryImportRow(ViewPort vp, BundleImageRow row, ImportType importMode, List<string> notes) {
         if (!File.Exists(row.PngPath)) {
            notes.Add($"Missing PNG: {row.PngPath}");
            return false;
         }

         if (vp.Model.GetTable(row.Anchor) is not ITableRun tableRun) {
            notes.Add($"Missing table '{row.Anchor}' in current ROM.");
            return false;
         }

         if (row.Index < 0 || row.Index >= tableRun.ElementCount) {
            notes.Add($"Skipped {Path.GetFileName(row.PngPath)} because row {row.Index} is outside '{row.Anchor}'.");
            return false;
         }

         var sprites = vp.Model
            .GetPointedChildren<ISpriteRun>(tableRun, row.Index)
            .Where(sprite => sprite is not ITilemapRun)
            .ToList();
         if (sprites.Count == 0) {
            notes.Add($"Skipped {Path.GetFileName(row.PngPath)} because '{row.Anchor}' row {row.Index} had no importable sprite.");
            return false;
         }

         var sprite = ResolveSprite(sprites, row);
         if (sprite == null) {
            notes.Add($"Skipped {Path.GetFileName(row.PngPath)} because no matching sprite slot could be resolved.");
            return false;
         }

         var pointerSource = ExportRomBundle.FindPointerSource(vp.Model, tableRun, row.Index, sprite.Start);
         var palettes = sprite
            .FindRelatedPalettes(vp.Model, pointerSource, includeAllTableIndex: true)
            .GroupBy(p => p.Start)
            .Select(group => group.First())
            .ToList();
         var palette = ResolvePalette(vp.Model, palettes, row);

         var spriteTool = vp.Tools.SpriteTool;
         if (spriteTool == null) {
            notes.Add("Sprite tool was not available for bulk import.");
            return false;
         }

         spriteTool.SpriteAddress = sprite.Start;
         if (palette != null) spriteTool.PaletteAddress = palette.Start;
         var error = spriteTool.TryImport(row.PngPath, importMode.ToString());
         if (error.HasError) {
            notes.Add($"{Path.GetFileName(row.PngPath)} -> {error.ErrorMessage}");
            return false;
         }

         return true;
      }

      private static ISpriteRun ResolveSprite(IReadOnlyList<ISpriteRun> sprites, BundleImageRow row) {
         if (TryParseHex(row.SpriteAddress, out var spriteAddress)) {
            var match = sprites.FirstOrDefault(sprite => sprite.Start == spriteAddress);
            if (match != null) return match;
         }

         if (row.SpriteIndex is int spriteIndex && spriteIndex >= 0 && spriteIndex < sprites.Count) {
            return sprites[spriteIndex];
         }

         return sprites.FirstOrDefault();
      }

      private static IPaletteRun ResolvePalette(IDataModel model, IReadOnlyList<IPaletteRun> palettes, BundleImageRow row) {
         if (palettes.Count == 0) return null;
         if (!string.IsNullOrWhiteSpace(row.Variant)) {
            var variantMatch = palettes.FirstOrDefault(palette => string.Equals(ExportRomBundle.GetPaletteVariantName(model, palette), row.Variant, StringComparison.OrdinalIgnoreCase));
            if (variantMatch != null) return variantMatch;
         }

         if (!string.IsNullOrWhiteSpace(row.PaletteSource)) {
            var sourceMatch = palettes.FirstOrDefault(palette => string.Equals(ExportRomBundle.GetPaletteSourceName(model, palette), row.PaletteSource, StringComparison.OrdinalIgnoreCase));
            if (sourceMatch != null) return sourceMatch;
         }

         return palettes[0];
      }

      private static string GetCell(IReadOnlyList<string> cells, IReadOnlyDictionary<string, int> headerMap, string column) {
         if (!headerMap.TryGetValue(column, out var index)) return string.Empty;
         if (index < 0 || index >= cells.Count) return string.Empty;
         return cells[index];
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

      private static bool TryParseIndex(string fileName, out int index) {
         index = -1;
         var separator = fileName.IndexOf('_');
         if (separator <= 0) return false;
         return int.TryParse(fileName.Substring(0, separator), NumberStyles.Integer, CultureInfo.InvariantCulture, out index);
      }

      private static int? TryParseSpriteIndex(string fileName) {
         var match = Regex.Match(fileName, @"_sprite(?<index>\d+)(?:\.[^.]+)?$", RegexOptions.IgnoreCase);
         if (!match.Success) return null;
         if (!int.TryParse(match.Groups["index"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)) return null;
         return result;
      }

      private static string TryParseVariant(string fileName) {
         var match = Regex.Match(fileName, @"\.(?<variant>[^.]+)$", RegexOptions.IgnoreCase);
         return match.Success ? match.Groups["variant"].Value : string.Empty;
      }

      private static bool TryParseHex(string value, out int result) {
         result = Pointer.NULL;
         return !string.IsNullOrWhiteSpace(value) &&
            int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result);
      }
   }
}
