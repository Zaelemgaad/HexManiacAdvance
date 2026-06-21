using HavenSoft.HexManiac.Core.Models;
using HavenSoft.HexManiac.Core.Models.Map;
using HavenSoft.HexManiac.Core.Models.Runs;
using HavenSoft.HexManiac.Core.Models.Runs.Sprites;
using HavenSoft.HexManiac.Core.ViewModels.Images;
using HavenSoft.HexManiac.Core.ViewModels.Map;
using HavenSoft.HexManiac.Core.ViewModels.Tools;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace HavenSoft.HexManiac.Core.ViewModels.QuickEditItems {
   public class ExportRomBundle : IQuickEditItem {
      private record OverworldSpriteExport(ISpriteRun Sprite, IPaletteRun Palette, string Variant);

      private readonly IFileSystem fileSystem;

      public string Name => "Export ROM Assets + Data";

      public string Description => "Dump the current ROM into a reusable bundle with bulk PNG exports, CSV data tables, and HMA metadata." + Environment.NewLine +
         "Recommended mode writes friendly assets. Toolchain mode also writes raw sprite and palette binaries for use in other tools.";

      public string WikiLink => string.Empty;

      public event EventHandler CanRunChanged;

      public ExportRomBundle(IFileSystem fileSystem) => this.fileSystem = fileSystem;

      public bool CanRun(IViewPort viewPort) => viewPort is ViewPort;

      public Task<ErrorInfo> Run(IViewPort viewPort) {
         if (viewPort is not ViewPort vp) return Task.FromResult(new ErrorInfo("Selected tab is expected to be a ROM data tab."));

         var mode = fileSystem.ShowOptions(
            "Export ROM Bundle",
            "What kind of export bundle do you want?",
            null,
            new VisualOption {
               Index = 0,
               Option = "Recommended",
               ShortDescription = "PNG + CSV + TOML",
               Description = "Exports the most useful graphics as PNG files, key data tables as CSV, and the current HMA metadata."
            },
            new VisualOption {
               Index = 1,
               Option = "Toolchain",
               ShortDescription = "Recommended + raw bins",
               Description = "Adds raw sprite and palette binaries beside the friendly exports so other ROM tools can ingest them more easily."
            },
            new VisualOption {
               Index = 2,
               Option = "Graphics Only",
               ShortDescription = "Sprites and icons",
               Description = "Exports only sprite/image assets and image manifests."
            },
            new VisualOption {
               Index = 3,
               Option = "Data Only",
               ShortDescription = "CSV + TOML",
               Description = "Exports only structured table data and HMA metadata."
            });

         if (mode < 0) return Task.FromResult(ErrorInfo.NoError);

         var baseFolder = fileSystem.OpenFolder();
         if (string.IsNullOrWhiteSpace(baseFolder)) return Task.FromResult(ErrorInfo.NoError);

         var exportGraphics = mode is 0 or 1 or 2;
         var exportData = mode is 0 or 1 or 3;
         var exportRawCompanions = mode == 1;

         var romName = Path.GetFileNameWithoutExtension(vp.FileName);
         var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
         var exportRoot = Path.Combine(baseFolder, $"{SanitizeName(romName)}_hma_export_{timestamp}");
         Directory.CreateDirectory(exportRoot);

         var imageManifest = new List<string> {
            "category,anchor,index,element_name,variant,sprite_address,palette_address,palette_source,pages,png_file,palette_bin,sprite_bin"
         };
         var dataManifest = new List<string> {
            "anchor,row_count,file"
         };
         var mapManifest = new List<string> {
            "bank,map,display_name,map_header_address,layout_address,blockmap_address,width,height,image_no_events,image_object_events,cells_csv"
         };
         var notes = new List<string>();

         try {
            WriteRomInfo(vp, exportRoot, mode);
            ExportMetadata(vp, exportRoot);

            if (exportGraphics) {
               foreach (var job in GetImageJobs()) {
                  ExportSpriteTable(vp, exportRoot, job.folder, job.anchor, exportRawCompanions, imageManifest, notes);
               }
            }

            if (exportData) {
               foreach (var job in GetDataJobs()) {
                  ExportDataTable(vp.Model, exportRoot, job.folder, job.anchor, dataManifest, notes);
               }
            }

            if (exportGraphics || exportData) {
               ExportMaps(vp, exportRoot, exportGraphics, exportData, mapManifest, notes);
            }

            if (exportGraphics) {
               File.WriteAllLines(Path.Combine(exportRoot, "graphics_manifest.csv"), imageManifest, Encoding.UTF8);
            }
            if (exportData) {
               File.WriteAllLines(Path.Combine(exportRoot, "data_manifest.csv"), dataManifest, Encoding.UTF8);
            }
            if (mapManifest.Count > 1) {
               File.WriteAllLines(Path.Combine(exportRoot, "maps_manifest.csv"), mapManifest, Encoding.UTF8);
            }

            if (notes.Count > 0) {
               File.WriteAllLines(Path.Combine(exportRoot, "notes.txt"), notes, Encoding.UTF8);
            }

            vp.RaiseMessage($"Exported ROM bundle to {exportRoot}");
            return Task.FromResult(ErrorInfo.NoError);
         } catch (Exception ex) {
            return Task.FromResult(new ErrorInfo("Export failed: " + ex.Message));
         }
      }

      public void TabChanged() => CanRunChanged?.Invoke(this, EventArgs.Empty);

      private static IReadOnlyList<(string folder, string anchor)> GetImageJobs() => new[] {
         ("graphics/pokemon/fronts", HardcodeTablesModel.FrontSpritesTable),
         ("graphics/pokemon/backs", HardcodeTablesModel.BackSpritesTable),
         ("graphics/pokemon/icons", HardcodeTablesModel.PokeIconsTable),
         ("graphics/trainers/fronts", HardcodeTablesModel.TrainerSpritesName),
         ("graphics/items/sprites", HardcodeTablesModel.ItemImagesTableName),
         ("graphics/items/balls", HardcodeTablesModel.BallSpritesTable),
         ("graphics/overworld", HardcodeTablesModel.OverworldSprites),
         ("graphics/overworld", "graphics.overworld.sprites2"),
         ("graphics/overworld", "graphics.overworld.sprites20k"),
         ("graphics/overworld", "graphics.overworld.pokemon"),
      };

      private static IReadOnlyList<(string folder, string anchor)> GetDataJobs() => new[] {
         ("data/pokemon", HardcodeTablesModel.PokemonNameTable),
         ("data/pokemon", HardcodeTablesModel.PokemonStatsTable),
         ("data/pokemon", HardcodeTablesModel.EvolutionTableName),
         ("data/pokemon", HardcodeTablesModel.LevelMovesTableName),
         ("data/pokemon", HardcodeTablesModel.EggMovesTableName),
         ("data/pokemon", HardcodeTablesModel.TradeTable),
         ("data/pokemon", HardcodeTablesModel.RegionalDexTableName),
         ("data/pokemon", HardcodeTablesModel.NationalDexTableName),
         ("data/moves", HardcodeTablesModel.MoveNamesTable),
         ("data/moves", HardcodeTablesModel.MoveDataTable),
         ("data/moves", HardcodeTablesModel.MoveTutors),
         ("data/moves", HardcodeTablesModel.TmMoves),
         ("data/moves", HardcodeTablesModel.HmMoves),
         ("data/moves", HardcodeTablesModel.TmCompatibility),
         ("data/moves", HardcodeTablesModel.TutorCompatibility),
         ("data/items", HardcodeTablesModel.ItemsTableName),
         ("data/items", HardcodeTablesModel.BerryTableName),
         ("data/abilities", HardcodeTablesModel.AbilityNamesTable),
         ("data/trainers", HardcodeTablesModel.TrainerClassNamesTable),
         ("data/trainers", HardcodeTablesModel.TrainerTableName),
         ("data/maps", HardcodeTablesModel.MapNameTable),
         ("data/maps", HardcodeTablesModel.WildTableName),
         ("data/maps", HardcodeTablesModel.FlySpawns),
         ("data/maps", HardcodeTablesModel.FlyConnections),
      };

      private static void WriteRomInfo(ViewPort vp, string exportRoot, int mode) {
         var info = new List<string> {
            $"ROM: {vp.FullFileName}",
            $"GameCode: {vp.Model.GetGameCode()}",
            $"Version: {vp.Singletons.MetadataInfo.DisplayVersion}",
            $"BaseVersion: {vp.Singletons.MetadataInfo.VersionNumber}",
            $"Exported: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            $"Mode: {mode switch { 0 => "Recommended", 1 => "Toolchain", 2 => "Graphics Only", 3 => "Data Only", _ => "Unknown" }}",
            $"ROM Size: {vp.Model.Count} bytes",
         };
         File.WriteAllLines(Path.Combine(exportRoot, "rom-info.txt"), info, Encoding.UTF8);
      }

      private static void ExportMetadata(ViewPort vp, string exportRoot) {
         var metadataFolder = Path.Combine(exportRoot, "metadata");
         Directory.CreateDirectory(metadataFolder);
         vp.Singletons.GameReferenceTables.TryGetValue(vp.Model.GetGameCode(), out var referenceTable);
         var metadata = vp.Model.ExportMetadata(referenceTable, vp.Singletons.MetadataInfo).Serialize();
         File.WriteAllLines(Path.Combine(metadataFolder, "rom.hma.toml"), metadata, Encoding.UTF8);
      }

      private void ExportSpriteTable(ViewPort vp, string exportRoot, string folder, string anchor, bool exportRawCompanions, List<string> manifest, List<string> notes) {
         var table = vp.Model.GetTable(anchor);
         if (table is not ITableRun tableRun) {
            notes.Add($"Skipped graphics table '{anchor}' because it was not present.");
            return;
         }

         if (anchor.StartsWith("graphics.overworld", StringComparison.OrdinalIgnoreCase)) {
            ExportOverworldSpriteTable(vp, exportRoot, folder, anchor, tableRun, exportRawCompanions, manifest, notes);
            return;
         }

         var targetFolder = Path.Combine(exportRoot, folder, SanitizeName(anchor));
         var digits = Math.Max(3, (tableRun.ElementCount - 1).ToString(CultureInfo.InvariantCulture).Length);
         var exportedAny = false;

         for (int i = 0; i < tableRun.ElementCount; i++) {
            var entryName = GetElementName(tableRun, i);
            var pointedSprites = vp.Model.GetPointedChildren<ISpriteRun>(tableRun, i).ToList();
            if (pointedSprites.Count == 0) continue;

            for (int spriteIndex = 0; spriteIndex < pointedSprites.Count; spriteIndex++) {
               var sprite = pointedSprites[spriteIndex];
               if (sprite is ITilemapRun) continue;
               var pointerSource = FindPointerSource(vp.Model, tableRun, i, sprite.Start);
               var palettes = sprite
                  .FindRelatedPalettes(vp.Model, pointerSource, includeAllTableIndex: true)
                  .GroupBy(p => p.Start)
                  .Select(group => group.First())
                  .ToList();
               if (palettes.Count == 0) palettes.Add(null);

               var stem = $"{i.ToString().PadLeft(digits, '0')}_{SanitizeName(entryName)}";
               if (pointedSprites.Count > 1) stem += $"_sprite{spriteIndex}";

               foreach (var paletteRun in palettes) {
                  var variant = GetPaletteVariantName(vp.Model, paletteRun);
                  var baseName = string.IsNullOrEmpty(variant) ? stem : $"{stem}.{variant}";
                  if (!exportedAny) {
                     Directory.CreateDirectory(targetFolder);
                     exportedAny = true;
                  }
                  var pngFile = Path.Combine(targetFolder, $"{baseName}.png");
                  ExportSingleSpriteImage(vp.Model, sprite, paletteRun, i, pngFile);

                  string paletteFile = string.Empty;
                  string spriteFile = string.Empty;

                  if (exportRawCompanions) {
                     if (paletteRun != null) {
                        paletteFile = Path.Combine(targetFolder, $"{baseName}.pal.bin");
                        File.WriteAllBytes(paletteFile, SerializePalette(GetPaletteForSinglePage(vp.Model, paletteRun)));
                     }

                     spriteFile = Path.Combine(targetFolder, $"{baseName}.sprite.bin");
                     File.WriteAllBytes(spriteFile, sprite.GetData());
                  }

                  if (sprite.Pages > 1) {
                     var pagesFile = Path.Combine(targetFolder, $"{baseName}.pages.png");
                     ExportSpritePagesImage(vp.Model, sprite, paletteRun, i, pagesFile);
                  }

                  manifest.Add(string.Join(",", new[] {
                     Csv(folder),
                     Csv(anchor),
                     Csv(i.ToString(CultureInfo.InvariantCulture)),
                     Csv(entryName),
                     Csv(variant),
                     Csv(sprite.Start.ToString("X6")),
                     Csv(paletteRun?.Start.ToString("X6") ?? string.Empty),
                     Csv(GetPaletteSourceName(vp.Model, paletteRun)),
                     Csv(sprite.Pages.ToString(CultureInfo.InvariantCulture)),
                     Csv(RelativePath(exportRoot, pngFile)),
                     Csv(RelativePath(exportRoot, paletteFile)),
                     Csv(RelativePath(exportRoot, spriteFile)),
                  }));
               }
            }
         }

         if (!exportedAny) {
            notes.Add($"Graphics table '{anchor}' was present but did not yield any exportable sprite entries.");
         }
      }

      private void ExportOverworldSpriteTable(ViewPort vp, string exportRoot, string folder, string anchor, ITableRun tableRun, bool exportRawCompanions, List<string> manifest, List<string> notes) {
         var targetFolder = Path.Combine(exportRoot, folder, SanitizeName(anchor));
         var digits = Math.Max(3, (tableRun.ElementCount - 1).ToString(CultureInfo.InvariantCulture).Length);
         var exportedAny = false;
         var modelTable = new ModelTable(vp.Model, tableRun);

         for (int i = 0; i < modelTable.Count; i++) {
            try {
               var entry = modelTable[i];
               var entryName = GetOverworldElementName(tableRun, entry, i);
               var exports = GetOverworldSpriteExports(vp.Model, anchor, entry).ToList();
               if (exports.Count == 0) continue;

               var stem = $"{i.ToString().PadLeft(digits, '0')}_{SanitizeName(entryName)}";
               for (int exportIndex = 0; exportIndex < exports.Count; exportIndex++) {
                  var export = exports[exportIndex];
                  var baseName = string.IsNullOrEmpty(export.Variant) ? stem : $"{stem}.{export.Variant}";
                  if (exports.Count > 1) baseName += $"_sprite{exportIndex}";
                  if (!exportedAny) {
                     Directory.CreateDirectory(targetFolder);
                     exportedAny = true;
                  }

                  var pngFile = Path.Combine(targetFolder, $"{baseName}.png");
                  ExportSingleSpriteImage(vp.Model, export.Sprite, export.Palette, 0, pngFile);

                  string paletteFile = string.Empty;
                  string spriteFile = string.Empty;
                  if (exportRawCompanions) {
                     if (export.Palette != null) {
                        paletteFile = Path.Combine(targetFolder, $"{baseName}.pal.bin");
                        File.WriteAllBytes(paletteFile, SerializePalette(GetPaletteForSinglePage(vp.Model, export.Palette, export.Sprite)));
                     }

                     spriteFile = Path.Combine(targetFolder, $"{baseName}.sprite.bin");
                     File.WriteAllBytes(spriteFile, export.Sprite.GetData());
                  }

                  if (export.Sprite.Pages > 1) {
                     var pagesFile = Path.Combine(targetFolder, $"{baseName}.pages.png");
                     ExportSpritePagesImage(vp.Model, export.Sprite, export.Palette, 0, pagesFile);
                  }

                  manifest.Add(string.Join(",", new[] {
                     Csv(folder),
                     Csv(anchor),
                     Csv(i.ToString(CultureInfo.InvariantCulture)),
                     Csv(entryName),
                     Csv(export.Variant),
                     Csv(export.Sprite.Start.ToString("X6")),
                     Csv(export.Palette?.Start.ToString("X6") ?? string.Empty),
                     Csv(GetPaletteSourceName(vp.Model, export.Palette)),
                     Csv(export.Sprite.Pages.ToString(CultureInfo.InvariantCulture)),
                     Csv(RelativePath(exportRoot, pngFile)),
                     Csv(RelativePath(exportRoot, paletteFile)),
                     Csv(RelativePath(exportRoot, spriteFile)),
                  }));
               }
            } catch (Exception ex) {
               notes.Add($"Skipped graphics table '{anchor}' entry {i}: {ex.Message}");
            }
         }

         if (!exportedAny) {
            notes.Add($"Graphics table '{anchor}' was present but did not yield any exportable sprite entries.");
         }
      }

      private void ExportDataTable(IDataModel model, string exportRoot, string folder, string anchor, List<string> manifest, List<string> notes) {
         var table = model.GetTable(anchor);
         if (table is not ITableRun tableRun) {
            notes.Add($"Skipped data table '{anchor}' because it was not present.");
            return;
         }

         var targetFolder = Path.Combine(exportRoot, folder);
         Directory.CreateDirectory(targetFolder);

         var headers = BuildHeaders(tableRun);
         var lines = new List<string> {
            string.Join(",", headers.Select(Csv))
         };
         var modelTable = new ModelTable(model, tableRun);
         for (int i = 0; i < modelTable.Count; i++) {
            var row = new List<string> {
               Csv(i.ToString(CultureInfo.InvariantCulture)),
               Csv(GetElementName(tableRun, i))
            };
            for (int fieldIndex = 0; fieldIndex < tableRun.ElementContent.Count; fieldIndex++) {
               var fieldName = tableRun.ElementContent[fieldIndex].Name;
               row.Add(Csv(SerializeField(modelTable[i], fieldName)));
            }
            lines.Add(string.Join(",", row));
         }

         var fileName = $"{SanitizeName(anchor)}.csv";
         var fullPath = Path.Combine(targetFolder, fileName);
         File.WriteAllLines(fullPath, lines, Encoding.UTF8);
         manifest.Add(string.Join(",", new[] {
            Csv(anchor),
            Csv(tableRun.ElementCount.ToString(CultureInfo.InvariantCulture)),
            Csv(RelativePath(exportRoot, fullPath)),
         }));
      }

      private static string[] BuildHeaders(ITableRun tableRun) {
         var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "index", "element_name" };
         var headers = new List<string> { "index", "element_name" };
         for (int i = 0; i < tableRun.ElementContent.Count; i++) {
            var name = tableRun.ElementContent[i].Name;
            if (string.IsNullOrWhiteSpace(name)) name = $"field_{i}";
            var unique = name;
            var suffix = 2;
            while (used.Contains(unique)) {
               unique = $"{name}_{suffix}";
               suffix += 1;
            }
            used.Add(unique);
            headers.Add(unique);
         }
         return headers.ToArray();
      }

      private void ExportMaps(ViewPort vp, string exportRoot, bool exportGraphics, bool exportData, List<string> manifest, List<string> notes) {
         var mapsTable = vp.Model.GetTable(HardcodeTablesModel.MapBankTable);
         if (mapsTable is not ITableRun) {
            notes.Add($"Skipped maps export because '{HardcodeTablesModel.MapBankTable}' was not present.");
            return;
         }

         var allMaps = AllMapsModel.Create(vp.Model);
         if (allMaps == null || allMaps.Count == 0) {
            notes.Add("Skipped maps export because no map banks were available.");
            return;
         }

         var format = new Format(vp.Model);
         var tutorials = new MapTutorialsViewModel();
         var overworldSprites = BlockMapViewModel.RenderOWs(vp.Model);
         var templates = new EventTemplate(vp.Singletons?.WorkDispatcher ?? InstantDispatch.Instance, vp.Model, vp.Tools.CodeTool.ScriptParser, overworldSprites);

         var graphicsFolder = Path.Combine(exportRoot, "graphics", "maps", "individual");
         var dataFolder = Path.Combine(exportRoot, "data", "maps", "blockmaps");
         var exportedAny = false;

         for (int bankIndex = 0; bankIndex < allMaps.Count; bankIndex++) {
            var bank = allMaps[bankIndex];
            if (bank == null) continue;

            for (int mapIndex = 0; mapIndex < bank.Count; mapIndex++) {
               var map = bank[mapIndex];
               if (map == null) continue;

               string displayName = $"{bankIndex}-{mapIndex}";
               try {
                  displayName = BlockMapViewModel.MapIDToText(vp.Model, bankIndex, mapIndex);
                  var layout = map.Layout;
                  var cells = map.Blocks;
                  if (layout?.Element == null || cells == null || cells.Start < 0 || layout.Width <= 0 || layout.Height <= 0) {
                     notes.Add($"Skipped map {bankIndex}.{mapIndex} ({displayName}) because its layout or blockmap was not readable.");
                     continue;
                  }

                  var stem = $"{bankIndex:D3}_{mapIndex:D3}_{SanitizeName(displayName)}_hdr_{map.Element.Start:X6}_blk_{cells.Start:X6}";
                  string imageNoEvents = string.Empty;
                  string imageObjectEvents = string.Empty;
                  string cellsCsv = string.Empty;

                  if (exportGraphics) {
                     Directory.CreateDirectory(graphicsFolder);
                     var mapView = new BlockMapViewModel(fileSystem, tutorials, vp, format, templates, bankIndex, mapIndex) {
                        IncludeBorders = false,
                        AllOverworldSprites = overworldSprites,
                        ShowEvents = MapDisplayOptions.NoEvents,
                     };

                     imageNoEvents = Path.Combine(graphicsFolder, $"{stem}.png");
                     fileSystem.SaveImage(mapView.PixelData, mapView.PixelWidth, imageNoEvents);

                     mapView.ShowEvents = MapDisplayOptions.ObjectEvents;
                     imageObjectEvents = Path.Combine(graphicsFolder, $"{stem}.objects.png");
                     fileSystem.SaveImage(mapView.PixelData, mapView.PixelWidth, imageObjectEvents);
                  }

                  if (exportData) {
                     Directory.CreateDirectory(dataFolder);
                     cellsCsv = Path.Combine(dataFolder, $"{stem}.cells.csv");
                     WriteMapCellsCsv(map, displayName, cellsCsv);
                  }

                  manifest.Add(string.Join(",", new[] {
                     Csv(bankIndex.ToString(CultureInfo.InvariantCulture)),
                     Csv(mapIndex.ToString(CultureInfo.InvariantCulture)),
                     Csv(displayName),
                     Csv(map.Element.Start.ToString("X6")),
                     Csv(layout.Element.Start.ToString("X6")),
                     Csv(cells.Start.ToString("X6")),
                     Csv(layout.Width.ToString(CultureInfo.InvariantCulture)),
                     Csv(layout.Height.ToString(CultureInfo.InvariantCulture)),
                     Csv(RelativePath(exportRoot, imageNoEvents)),
                     Csv(RelativePath(exportRoot, imageObjectEvents)),
                     Csv(RelativePath(exportRoot, cellsCsv)),
                  }));
                  exportedAny = true;
               } catch (Exception ex) {
                  notes.Add($"Skipped map {bankIndex}.{mapIndex} ({displayName}): {ex.Message}");
               }
            }
         }

         if (!exportedAny) {
            notes.Add("Maps export did not produce any files.");
         }
      }

      private static void WriteMapCellsCsv(MapModel map, string displayName, string fileName) {
         var layout = map.Layout;
         var cells = map.Blocks;
         if (layout?.Element == null || cells == null || cells.Start < 0) return;

         var lines = new List<string> {
            "bank,map,display_name,x,y,cell_address,raw_block,block_index,collision"
         };

         for (int y = 0; y < cells.Height; y++) {
            for (int x = 0; x < cells.Width; x++) {
               var address = cells.Start + ((y * cells.Width) + x) * 2;
               var raw = cells.Model.ReadMultiByteValue(address, 2);
               var cell = cells[x, y];
               lines.Add(string.Join(",", new[] {
                  Csv(map.Group.ToString(CultureInfo.InvariantCulture)),
                  Csv(map.Map.ToString(CultureInfo.InvariantCulture)),
                  Csv(displayName),
                  Csv(x.ToString(CultureInfo.InvariantCulture)),
                  Csv(y.ToString(CultureInfo.InvariantCulture)),
                  Csv(address.ToString("X6")),
                  Csv(raw.ToString("X4")),
                  Csv(cell.Tile.ToString(CultureInfo.InvariantCulture)),
                  Csv(cell.Collision.ToString(CultureInfo.InvariantCulture)),
               }));
            }
         }

         File.WriteAllLines(fileName, lines, Encoding.UTF8);
      }

      private void ExportSingleSpriteImage(IDataModel model, ISpriteRun sprite, IPaletteRun paletteRun, int tableIndex, string fileName) {
         var pixels = sprite.GetPixels(model, 0, tableIndex);
         var prepared = PrepareIndexedExport(model, sprite, paletteRun, pixels, preferAllColors: false);
         SaveSpriteImage(prepared.pixels, prepared.palette, prepared.initialBlankPages, fileName);
      }

      private void ExportSpritePagesImage(IDataModel model, ISpriteRun sprite, IPaletteRun paletteRun, int tableIndex, string fileName) {
         var (pixels, palette, initialBlankPages) = BuildVerticalStrip(model, sprite, paletteRun, tableIndex);
         SaveSpriteImage(pixels, palette, initialBlankPages, fileName);
      }

      private static (int[,] pixels, IReadOnlyList<short> palette, int initialBlankPages) BuildVerticalStrip(IDataModel model, ISpriteRun sprite, IPaletteRun paletteRun, int tableIndex) {
         var firstPage = sprite.GetPixels(model, 0, tableIndex);
         var width = firstPage.GetLength(0);
         var height = firstPage.GetLength(1);
         var strip = new int[width, height * sprite.Pages];
         var initialBlankPages = paletteRun?.PaletteFormat.InitialBlankPages ?? 0;

         for (int page = 0; page < sprite.Pages; page++) {
            var pagePixels = sprite.GetPixels(model, page, tableIndex);
            var palOffset = paletteRun == null ? 0 : (page % Math.Max(1, paletteRun.Pages)) * 16;
            for (int x = 0; x < width; x++) {
               for (int y = 0; y < height; y++) {
                  var pixel = pagePixels[x, y] + palOffset;
                  pixel = Math.Max(0, pixel - (initialBlankPages << 4));
                  strip[x, page * height + y] = pixel;
               }
            }
         }

         return PrepareIndexedExport(model, sprite, paletteRun, strip, preferAllColors: true);
      }

      private static (int[,] pixels, IReadOnlyList<short> palette, int initialBlankPages) PrepareIndexedExport(IDataModel model, ISpriteRun sprite, IPaletteRun paletteRun, int[,] rawPixels, bool preferAllColors) {
         if (sprite.SpriteFormat.BitsPerPixel == 8) {
            var colors = paletteRun?.AllColors(model) ?? TileViewModel.CreateDefaultPalette(256);
            return (rawPixels, colors, 0);
         }

         if (paletteRun == null) {
            return (rawPixels, TileViewModel.CreateDefaultPalette(16), 0);
         }

         var initialBlankPages = paletteRun.PaletteFormat.InitialBlankPages;
         var minPixel = int.MaxValue;
         var maxPixel = int.MinValue;
         foreach (var pixel in rawPixels) {
            if (pixel < minPixel) minPixel = pixel;
            if (pixel > maxPixel) maxPixel = pixel;
         }

         if (!preferAllColors) {
            var minGroup = minPixel / 16;
            var maxGroup = maxPixel / 16;
            if (minGroup == maxGroup) {
               var pageIndex = minGroup - initialBlankPages;
               if (pageIndex >= 0 && pageIndex < paletteRun.Pages) {
                  var normalized = ClonePixels(rawPixels);
                  NormalizePixels(normalized, minGroup << 4);
                  var palette = paletteRun.GetPalette(model, pageIndex);
                  if (PixelRangeFits(normalized, palette.Count)) {
                     return (normalized, palette, 0);
                  }
               }
            }
         }

         var allColors = paletteRun.AllColors(model);
         var allPagePixels = ClonePixels(rawPixels);
         NormalizePixels(allPagePixels, initialBlankPages << 4);
         if (PixelRangeFits(allPagePixels, allColors.Count)) {
            return (allPagePixels, allColors, 0);
         }

         var firstPalette = GetPaletteForSinglePage(model, paletteRun, sprite);
         var fallbackPixels = ClonePixels(rawPixels);
         NormalizePixels(fallbackPixels, initialBlankPages << 4);
         return (fallbackPixels, firstPalette, 0);
      }

      private void SaveSpriteImage(int[,] pixels, IReadOnlyList<short> palette, int initialBlankPages, string fileName) {
         Directory.CreateDirectory(Path.GetDirectoryName(fileName));
         if (palette.Count > 256) {
            var rendered = SpriteTool.Render(pixels, palette, initialBlankPages, 0);
            fileSystem.SaveImage(rendered, pixels.GetLength(0), fileName);
         } else {
            var preparedPixels = (int[,])pixels.Clone();
            if (initialBlankPages > 0) {
               for (int x = 0; x < preparedPixels.GetLength(0); x++) {
                  for (int y = 0; y < preparedPixels.GetLength(1); y++) {
                     preparedPixels[x, y] = Math.Max(0, preparedPixels[x, y] - (initialBlankPages << 4));
                  }
               }
            }
            fileSystem.SaveImage(preparedPixels, palette, fileName);
         }
      }

      private static int[,] ClonePixels(int[,] pixels) => (int[,])pixels.Clone();

      private static void NormalizePixels(int[,] pixels, int offset) {
         if (offset == 0) return;
         for (int x = 0; x < pixels.GetLength(0); x++) {
            for (int y = 0; y < pixels.GetLength(1); y++) {
               pixels[x, y] = Math.Max(0, pixels[x, y] - offset);
            }
         }
      }

      private static bool PixelRangeFits(int[,] pixels, int paletteCount) {
         for (int x = 0; x < pixels.GetLength(0); x++) {
            for (int y = 0; y < pixels.GetLength(1); y++) {
               var pixel = pixels[x, y];
               if (pixel < 0 || pixel >= paletteCount) return false;
            }
         }
         return true;
      }

      private static IReadOnlyList<short> GetRenderPalette(IDataModel model, ISpriteRun sprite, IPaletteRun paletteRun) {
         if (sprite.SpriteFormat.BitsPerPixel == 1) return new short[] { 0, 0b0_11111_11111_11111 };
         if (sprite.SpriteFormat.BitsPerPixel == 2) return TileViewModel.CreateDefaultPalette(4);
         if (paletteRun == null) {
            return TileViewModel.CreateDefaultPalette(sprite.SpriteFormat.BitsPerPixel == 8 ? 256 : 16);
         }
         return sprite.SpriteFormat.BitsPerPixel == 8 ? paletteRun.AllColors(model) : GetPaletteForSinglePage(model, paletteRun);
      }

      private static IReadOnlyList<short> GetPaletteForSinglePage(IDataModel model, IPaletteRun paletteRun, ISpriteRun sprite = null) {
         if (paletteRun == null) return sprite?.SpriteFormat.BitsPerPixel == 8 ? TileViewModel.CreateDefaultPalette(256) : TileViewModel.CreateDefaultPalette(16);
         var page = paletteRun.PaletteFormat.InitialBlankPages;
         if (page >= paletteRun.Pages) page = 0;
         return paletteRun.GetPalette(model, page);
      }

      private static byte[] SerializePalette(IReadOnlyList<short> palette) {
         var data = new byte[palette.Count * 2];
         for (int i = 0; i < palette.Count; i++) {
            data[i * 2 + 0] = (byte)(palette[i] & 0xFF);
            data[i * 2 + 1] = (byte)((palette[i] >> 8) & 0xFF);
         }
         return data;
      }

      private static IEnumerable<OverworldSpriteExport> GetOverworldSpriteExports(IDataModel model, string anchor, ModelArrayElement entry) {
         if (entry.TryGetSubTable("data", out var dataTable) && dataTable?.Count > 0) {
            foreach (var export in GetOverworldSpriteExportsFromData(model, anchor, dataTable[0])) yield return export;
            yield break;
         }

         foreach (var export in GetOverworldSpriteExportsFromData(model, anchor, entry)) yield return export;
      }

      private static IEnumerable<OverworldSpriteExport> GetOverworldSpriteExportsFromData(IDataModel model, string anchor, ModelArrayElement data) {
         if (data == null) yield break;

         if (data.TryGetSubTable("sprites", out var sprites) && sprites?.Run is ISpriteRun spriteListRun) {
            foreach (var export in BuildOverworldSpriteExports(model, data.Start, spriteListRun)) yield return export;
            yield break;
         }

         if (data.HasField("sprite")) {
            var spriteAddress = data.GetAddress("sprite");
            if (model.GetNextRun(spriteAddress) is ISpriteRun spriteRun && spriteRun.Start == spriteAddress) {
               foreach (var export in BuildOverworldSpriteExports(model, data.Start, spriteRun)) yield return export;
            }
         }
      }

      private static IEnumerable<OverworldSpriteExport> BuildOverworldSpriteExports(IDataModel model, int primarySource, ISpriteRun spriteRun) {
         var palettes = spriteRun
            .FindRelatedPalettes(model, primarySource, includeAllTableIndex: true)
            .GroupBy(p => p.Start)
            .Select(group => group.First())
            .ToList();
         if (palettes.Count == 0) palettes.Add(null);

         foreach (var palette in palettes) {
            yield return new OverworldSpriteExport(spriteRun, palette, GetPaletteVariantName(model, palette));
         }
      }

      private static string GetOverworldElementName(ITableRun tableRun, ModelArrayElement entry, int index) {
         var elementName = GetElementName(tableRun, index);
         if (!elementName.StartsWith("entry_", StringComparison.OrdinalIgnoreCase)) return elementName;
         if (entry.TryGetValue("paletteid", out var paletteId)) return $"{elementName}_pal_{paletteId:X4}";
         if (entry.TryGetValue("tag", out var tag)) return $"{elementName}_tag_{tag:X4}";
         if (entry.TryGetValue("id", out var id)) return $"{elementName}_id_{id:X4}";
         return elementName;
      }

      internal static int FindPointerSource(IDataModel model, ITableRun tableRun, int elementIndex, int destination) {
         var elementStart = tableRun.Start + tableRun.ElementLength * elementIndex;
         var offset = 0;
         foreach (var segment in tableRun.ElementContent) {
            if (segment is ArrayRunPointerSegment) {
               var pointerAddress = elementStart + offset;
               if (model.ReadPointer(pointerAddress) == destination) return pointerAddress;
            }
            offset += segment.Length;
         }
         return -1;
      }

      internal static string GetElementName(ITableRun tableRun, int index) {
         if (tableRun.ElementNames != null && index >= 0 && index < tableRun.ElementNames.Count && !string.IsNullOrWhiteSpace(tableRun.ElementNames[index])) {
            return tableRun.ElementNames[index];
         }
         return $"entry_{index}";
      }

      internal static string GetPaletteVariantName(IDataModel model, IPaletteRun paletteRun) {
         if (paletteRun == null) return "default";
         var source = GetPaletteSourceName(model, paletteRun);
         return source switch {
            HardcodeTablesModel.PokePalettesTable => "normal",
            HardcodeTablesModel.ShinyPalettesTable => "shiny",
            HardcodeTablesModel.PokeIconPalettesTable => "icon",
            HardcodeTablesModel.BallPalettesTable => "ball",
            _ => !string.IsNullOrWhiteSpace(source) ? SanitizeName(source.Split('.').Last()) : $"palette_{paletteRun.Start:X6}",
         };
      }

      internal static string GetPaletteSourceName(IDataModel model, IPaletteRun paletteRun) {
         if (paletteRun == null) return string.Empty;
         foreach (var source in paletteRun.PointerSources) {
            if (model.GetNextRun(source) is ITableRun tableRun) {
               var name = model.GetAnchorFromAddress(-1, tableRun.Start);
               if (!string.IsNullOrWhiteSpace(name)) return name;
            }
         }
         return model.GetAnchorFromAddress(-1, paletteRun.Start) ?? string.Empty;
      }

      private static string SerializeField(ModelArrayElement element, string fieldName) {
         if (string.IsNullOrEmpty(fieldName)) return string.Empty;
         try {
            var value = element.Serialize(fieldName) ?? string.Empty;
            return value.Replace("\r\n", "\\n").Replace("\n", "\\n");
         } catch {
            try {
               var fallback = element[fieldName]?.ToString() ?? string.Empty;
               return fallback.Replace("\r\n", "\\n").Replace("\n", "\\n");
            } catch {
               return string.Empty;
            }
         }
      }

      internal static string RelativePath(string root, string path) {
         if (string.IsNullOrWhiteSpace(path)) return string.Empty;
         return Path.GetRelativePath(root, path).Replace('\\', '/');
      }

      internal static string Csv(string value) {
         value ??= string.Empty;
         return "\"" + value.Replace("\"", "\"\"") + "\"";
      }

      internal static string SanitizeName(string value) {
         if (string.IsNullOrWhiteSpace(value)) return "unnamed";
         var builder = new StringBuilder(value.Length);
         foreach (var ch in value) {
            if (char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_') {
               builder.Append(ch);
            } else {
               builder.Append('_');
            }
         }
         var sanitized = builder.ToString().Trim('_');
         return string.IsNullOrWhiteSpace(sanitized) ? "unnamed" : sanitized;
      }
   }
}
