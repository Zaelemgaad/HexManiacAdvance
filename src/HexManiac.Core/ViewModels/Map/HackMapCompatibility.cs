using HavenSoft.HexManiac.Core.Models;
using HavenSoft.HexManiac.Core.Models.Map;
using HavenSoft.HexManiac.Core.Models.Runs;
using HavenSoft.HexManiac.Core.ViewModels.DataFormats;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace HavenSoft.HexManiac.Core.ViewModels.Map {
   internal static class HackMapCompatibility {
      internal sealed record KnownMapEntry(int Group, int Map, string DisplayName) {
         public int MapId => Group * 1000 + Map;
      }

      private sealed record AppliedProfileState(string Id, IReadOnlyCollection<int>? ValidMapIds, IReadOnlyList<KnownMapEntry>? KnownMaps);

      private static readonly string[] RepairableAnchorNames = {
         HardcodeTablesModel.MapBankTable,
         HardcodeTablesModel.MapLayoutTable,
         HardcodeTablesModel.MapNameTable,
         HardcodeTablesModel.FlySpawns,
         HardcodeTablesModel.FlyConnections,
         HardcodeTablesModel.OverworldSprites,
         HardcodeTablesModel.OverworldPalettes,
      };

      private sealed record HackProfile(
         string Id,
         string ReferenceCode,
         int? MapBankAddress = null,
         int? MapBankCount = null,
         int? MapNameAddress = null,
         int? MapNameCount = null,
         int? MapLayoutAddress = null,
         int? MapLayoutCount = null,
         int? SparseLayoutAddress = null,
         int? SparseLayoutCount = null,
         string? MapShortcutImage = null,
         string? MapShortcutDestination = null,
         IReadOnlyList<StoredAnchor>? AnchorOverrides = null,
         IReadOnlyCollection<int>? ValidMapIds = null,
         IReadOnlyList<KnownMapEntry>? KnownMaps = null
      );

      private static readonly ConditionalWeakTable<IDataModel, AppliedProfileState> AppliedProfiles = new();
      private static readonly int[] HeartNSoulBankCounts = {
         7, 7, 7, 7, 71, 5, 5, 6, 5, 29, 9, 10, 6, 6, 6, 5, 5, 7,
         6, 9, 7, 18, 10, 12, 1, 7, 27, 28, 91, 0, 27, 126, 113, 126, 74, 129,
      };
      private const int RomBase = 0x08000000;
      private const int HeartNSoulNativeBankTable = 0xF39740;
      private const int HeartNSoulSyntheticBankTable = 0x1577000;
      private const int HeartNSoulMapNameTable = 0x96DB40;
      private const int HeartNSoulMapNameCount = 213;
      private const int HeartNSoulLayoutTable = 0xF31258;
      private const int HeartNSoulLayoutCount = 879;
      private const int HeartNSoulOverworldPaletteTable = 0x86AAC4;
      private const int HeartNSoulOverworldPaletteCount = 89;
      private const int HeartNSoulOverworldSpriteTable = 0x859318;
      private const int HeartNSoulOverworldSpriteCount = 246;
      private const int RadicalRedMapBankTable = 0x3526A8;
      private const int RadicalRedMapBankCount = 43;
      private const int RadicalRedMapNameTable = 0x3F1CAC;
      private const int RadicalRedMapNameCount = 109;
      private const int RadicalRedLayoutTable = 0x73956C;
      private const int RadicalRedLayoutCount = 395;
      private const int RadicalRedOverworldPaletteTable = 0x35CCC8;
      private const int RadicalRedOverworldSpriteTable = 0xEB1000;
      private const int RadicalRedOverworldSpriteCount = 240;
      private const int RadicalRedOverworldPalette2Table = 0x3A5340;
      private const int RadicalRedOverworldPalette2Count = 2;
      private const int RadicalRedOverworldSprite2Table = 0x3A0010;
      private const int RadicalRedOverworldSprite2Count = 36;
      private const int RadicalRedFirstPersonViewTable = 0x43E9E8;
      private const int RadicalRedFirstPersonViewCount = 28;
      private const int RadicalRedTextColorTable = 0x464300;
      private const int RadicalRedReflectionPalettePlayerTable = 0x3A5208;
      private const int RadicalRedReflectionPaletteSlot10Table = 0x3A5278;
      private const int FrlgPrimaryTilesAndBlocks = 640;
      private const int FrlgPrimaryPalettes = 7;
      private const int RsePrimaryTilesAndBlocks = 512;
      private const int RsePrimaryPalettes = 6;

      private static readonly HackProfile Gaia = new("Gaia", HardcodeTablesModel.FireRed, 0x3528DC, 27);
      private static readonly HackProfile InclementEmerald = new("Inclement Emerald", HardcodeTablesModel.Emerald, 0x54AE20, 35);
      private static readonly HackProfile InclementEmeraldBeta = new("Inclement Emerald Beta", HardcodeTablesModel.Emerald, 0x547AF0, 35);
      private static readonly HackProfile HeartNSoul = new(
         "Heart n Soul",
         HardcodeTablesModel.Emerald,
         MapBankAddress: HeartNSoulSyntheticBankTable,
         MapBankCount: HeartNSoulBankCounts.Length,
         MapNameAddress: HeartNSoulMapNameTable,
         MapNameCount: HeartNSoulMapNameCount,
         MapLayoutAddress: HeartNSoulLayoutTable,
         MapLayoutCount: HeartNSoulLayoutCount,
         MapShortcutImage: "data.maps.banks/4/maps/0/map/0/layout/0/blockmap/",
         MapShortcutDestination: "maps.bank4.new bark town.4-0",
         AnchorOverrides: new[] {
            new StoredAnchor(HeartNSoulOverworldPaletteTable, HardcodeTablesModel.OverworldPalettes, $"[pal<`ucp4`> id:|h unused:]{HeartNSoulOverworldPaletteCount}"),
            new StoredAnchor(HeartNSoulOverworldSpriteTable, HardcodeTablesModel.OverworldSprites, $"[data<[starterbytes:|h paletteid:|h secondid:|h length: width: height: info.|t|palSlot::|shadowSize:|inanimate.|reflectionPalette. footprint.owfootprints unused: distribution<> sizedraw<> animation<> sprites<`osl`> ramstore<>]1>]{HeartNSoulOverworldSpriteCount}"),
         }
      );
      private static readonly HackProfile RadicalRed = new(
         "Radical Red",
         HardcodeTablesModel.FireRed,
         MapBankAddress: RadicalRedMapBankTable,
         MapBankCount: RadicalRedMapBankCount,
         MapNameAddress: RadicalRedMapNameTable,
         MapNameCount: RadicalRedMapNameCount,
         MapLayoutAddress: RadicalRedLayoutTable,
         MapLayoutCount: RadicalRedLayoutCount,
         MapShortcutImage: "data.maps.banks/3/maps/0/map/0/layout/0/blockmap/",
         MapShortcutDestination: "maps.bank3.pallet town.3-0",
         AnchorOverrides: new[] {
            new StoredAnchor(RadicalRedOverworldPaletteTable, HardcodeTablesModel.OverworldPalettes, "[pal<`ucp4`> id:|h unused:]!0000000000000000"),
            new StoredAnchor(RadicalRedOverworldSpriteTable, HardcodeTablesModel.OverworldSprites, $"[data<[starterbytes:|h paletteid:|h secondid:|h length: width: height: info.|t|palSlot::|shadowSize:|inanimate.|reflectionPalette. footprint.owfootprints unused: distribution<> sizedraw<> animation<> sprites<`osl`> ramstore<>]1>]{RadicalRedOverworldSpriteCount}"),
            new StoredAnchor(RadicalRedOverworldPalette2Table, "graphics.overworld.palettes2", $"[pal<`ucp4`> id:|h unused:]{RadicalRedOverworldPalette2Count}"),
            new StoredAnchor(RadicalRedOverworldSprite2Table, "graphics.overworld.sprites2", $"[data<[starterbytes:|h paletteid:|h a<> b<> sprites<`osl|graphics.overworld.palettes2:id=`> d<> e<>]1>]{RadicalRedOverworldSprite2Count}"),
            new StoredAnchor(RadicalRedFirstPersonViewTable, "graphics.overworld.firstpersonview.sprites", $"[id.data.maps.names+88 transition.transitiontype worldmapflag:|h tileset<`lzt4|graphics.overworld.firstpersonview.sprites`> tilemap<`lzm4x32x20|graphics.overworld.firstpersonview.sprites`> pal<`ucp4:DE`>]{RadicalRedFirstPersonViewCount}"),
            new StoredAnchor(RadicalRedTextColorTable, "graphics.overworld.textcolor", "[data.|t|low::|high::]76"),
            new StoredAnchor(RadicalRedReflectionPalettePlayerTable, "graphics.overworld.reflection.palettes.player", "[normalPalette:|h padding: pointer<[normalReflection:|h multiplayerReflection:|h unused: unused:]1>]!FF11"),
            new StoredAnchor(RadicalRedReflectionPaletteSlot10Table, "graphics.overworld.reflection.palettes.slot10", "[normalPalette:|h padding: pointer<[normalReflection:|h multiplayerReflection:|h unused: unused:]1>]!FF11"),
         }
      );
      private static readonly HackProfile ShinyGoldSigma = new(
         "Shiny Gold Sigma",
         HardcodeTablesModel.FireRed,
         SparseLayoutAddress: 0x829CD8,
         SparseLayoutCount: 532,
         MapShortcutImage: "data.maps.banks/0/maps/12/map/0/layout/0/blockmap/",
         MapShortcutDestination: "maps.bank0.route 3.0-12",
         AnchorOverrides: new[] {
            new StoredAnchor(0x829CD8, HardcodeTablesModel.MapLayoutTable, "[layout<[width:: height:: borderblock<> blockmap<`blm`> blockdata1<[isCompressed. isSecondary. padding: tileset<> pal<`ucp4:0123456789ABCDEF`> blockset<> animation<> attributes<>]1> blockdata2<[isCompressed. isSecondary. padding: tileset<> pal<`ucp4:0123456789ABCDEF`> blockset<> animation<> attributes<>]1> borderwidth. borderheight. unused:]1>]532"),
            new StoredAnchor(0x250C04, HardcodeTablesModel.MoveDataTable, "[effect.moveeffectoptions power. type.data.pokemon.type.names accuracy. pp. effectAccuracy. target|b[]movetarget priority.|z info|b[]moveinfo unused. unused:]data.pokemon.moves.names"),
            new StoredAnchor(0x39FDB0, HardcodeTablesModel.OverworldSprites, "[data<[starterbytes:|h paletteid:|h secondid:|h length: width: height: info.|t|palSlot::|shadowSize:|inanimate.|reflectionPalette. footprint.owfootprints unused: distribution<> sizedraw<> animation<> sprites<`osl`> ramstore<>]1>]189"),
         },
         ValidMapIds: KnownHackMaps.ShinyGoldSigma.Select(map => map.MapId).ToHashSet(),
         KnownMaps: KnownHackMaps.ShinyGoldSigma
      );

      public static IReadOnlyList<string> Apply(string fileName, IDataModel model, Singletons singletons) {
         if (string.IsNullOrEmpty(fileName) || model == null || singletons == null) return Array.Empty<string>();

         var profile = DetectProfile(fileName, model);
         var referenceCode = profile?.ReferenceCode ?? NormalizeReferenceCode(model.GetGameCode(), singletons.GameReferenceTables);
         if (referenceCode == null || !singletons.GameReferenceTables.TryGetValue(referenceCode, out var references)) return Array.Empty<string>();

         var notes = new List<string>();
         var anchors = new List<StoredAnchor>();
         var preparedState = PrepareProfileData(model, profile, notes);
         AddReferenceRepairs(model, references, anchors, profile?.MapBankAddress != null);
         AddProfileOverrides(model, references, anchors, profile);
         if (anchors.Count == 0) {
            RememberProfile(model, profile, preparedState);
            ApplyGotoShortcutOverride(model, profile);
            return Array.Empty<string>();
         }

         var requestedNames = anchors.Select(anchor => anchor.Name).Distinct().ToList();
         model.LoadMetadata(new StoredMetadata(anchors: anchors));
         ApplyGotoShortcutOverride(model, profile);
         RememberProfile(model, profile, preparedState);

         var appliedNames = requestedNames.Where(name => ITableRunExtensions.GetTable(model, name) != null).ToList();
         appliedNames.InsertRange(0, notes);
         if (profile != null && appliedNames.Count > 0) {
            appliedNames.Insert(0, $"profile={profile.Id}");
         }

         return appliedNames;
      }

      public static bool IsKnownGoodMap(IDataModel model, int group, int map) {
         if (model == null) return true;
         if (!AppliedProfiles.TryGetValue(model, out var state)) return true;
         if (state.ValidMapIds == null || state.ValidMapIds.Count == 0) return true;
         return state.ValidMapIds.Contains(group * 1000 + map);
      }

      public static bool TryResolveConnectionTarget(IDataModel model, int sourceGroup, int sourceMap, int rawMapGroup, int rawMapNum, out int resolvedGroup, out int resolvedMap) {
         resolvedGroup = rawMapGroup;
         resolvedMap = rawMapNum;
         if (model == null) return true;

         if (IsHeartNSoul(model)) {
            // HnS uses 0 as a same-bank placeholder for many Johto/Kanto route
            // connections instead of repeating the current bank id. Treat those
            // rows as local-bank links when the target map exists there.
            if (rawMapGroup == 0 && IsKnownGoodMap(model, sourceGroup, rawMapNum)) {
               resolvedGroup = sourceGroup;
               resolvedMap = rawMapNum;
               return true;
            }
         }

         return IsKnownGoodMap(model, resolvedGroup, resolvedMap);
      }

      public static IReadOnlyList<KnownMapEntry>? GetKnownMaps(IDataModel model) {
         if (model == null) return null;
         return AppliedProfiles.TryGetValue(model, out var state) ? state.KnownMaps : null;
      }

      public static bool UsesFrlgBlocksetBudgets(IDataModel model) {
         if (model == null) return false;
         if (model.IsFRLG()) return true;
         return IsHeartNSoul(model);
      }

      public static int GetPrimaryTilesAndBlocks(IDataModel model) => UsesFrlgBlocksetBudgets(model) ? FrlgPrimaryTilesAndBlocks : RsePrimaryTilesAndBlocks;

      public static int GetPrimaryPaletteCount(IDataModel model) => UsesFrlgBlocksetBudgets(model) ? FrlgPrimaryPalettes : RsePrimaryPalettes;

      public static bool TryGetKnownMapName(IDataModel model, int group, int map, out string displayName) {
         displayName = null;
         var knownMaps = GetKnownMaps(model);
         if (knownMaps == null) return false;
         var mapId = group * 1000 + map;
         foreach (var knownMap in knownMaps) {
            if (knownMap.MapId != mapId) continue;
            displayName = knownMap.DisplayName;
            return true;
         }

         return false;
      }

      private static HackProfile DetectProfile(string fileName, IDataModel model) {
         var name = Path.GetFileName(fileName).ToLowerInvariant();
         if (name.Contains("pokemon gaia")) return Gaia;
         if (name.Contains("pokemon heartnsoul")) return HeartNSoul;
         if (name.Contains("pokemon radical fire red") || name.Contains("radical red")) return RadicalRed;
         if (name.Contains("pokemon inclement emerald v1.13")) return InclementEmerald;
         if (name.Contains("u_e_inclement_emerald_beta_1.1.3")) return InclementEmeraldBeta;
         if (name.Contains("pokemon shiny gold sigma")) return ShinyGoldSigma;
         if (LooksLikeHeartNSoul(model)) return HeartNSoul;
         if (LooksLikeRadicalRed(model)) return RadicalRed;
         if (LooksLikeMapBankProfile(model, Gaia)) return Gaia;
         if (LooksLikeMapBankProfile(model, InclementEmerald)) return InclementEmerald;
         if (LooksLikeMapBankProfile(model, InclementEmeraldBeta)) return InclementEmeraldBeta;
         if (LooksLikeSparseLayoutProfile(model, ShinyGoldSigma)) return ShinyGoldSigma;
         return null;
      }

      private static void RememberProfile(IDataModel model, HackProfile? profile, AppliedProfileState? preparedState = null) {
         if (model == null) return;
         AppliedProfiles.Remove(model);
         if (preparedState != null) {
            AppliedProfiles.Add(model, preparedState);
            return;
         }
         if (profile == null) return;
         AppliedProfiles.Add(model, new AppliedProfileState(profile.Id, profile.ValidMapIds, profile.KnownMaps));
      }

      private static string NormalizeReferenceCode(string gameCode, IReadOnlyDictionary<string, GameReferenceTables> tables) {
         if (tables.ContainsKey(gameCode)) return gameCode;
         return gameCode switch {
            "PUVV0" => HardcodeTablesModel.FireRed,
            "AXVE2" => HardcodeTablesModel.Ruby1_1,
            "AXPE2" => HardcodeTablesModel.Sapphire1_1,
            _ => null,
         };
      }

      private static void AddReferenceRepairs(IDataModel model, GameReferenceTables references, IList<StoredAnchor> anchors, bool skipMapBanks) {
         foreach (var name in RepairableAnchorNames) {
            if (skipMapBanks && name == HardcodeTablesModel.MapBankTable) continue;
            if (ITableRunExtensions.GetTable(model, name) != null) continue;
            var reference = references[name];
            if (reference == null) continue;
            if (!TryGetReferenceDestination(model, reference, out var address)) continue;
            UpsertAnchor(anchors, new StoredAnchor(address, name, reference.Format));
         }
      }

      private static void AddProfileOverrides(IDataModel model, GameReferenceTables references, IList<StoredAnchor> anchors, HackProfile profile) {
         if (profile == null) return;

         if (profile.MapBankAddress is int bankAddress && profile.MapBankCount is int bankCount) {
            var bankReference = references[HardcodeTablesModel.MapBankTable];
            if (bankReference != null) {
               var currentTable = ITableRunExtensions.GetTable(model, HardcodeTablesModel.MapBankTable);
               if (currentTable == null || currentTable.Start != bankAddress || currentTable.ElementCount != bankCount) {
                  var format = OverrideTrailingCount(bankReference.Format, bankCount);
                  UpsertAnchor(anchors, new StoredAnchor(bankAddress, HardcodeTablesModel.MapBankTable, format));
               }
            }
         }

         if (profile.MapLayoutAddress is int layoutAddress && profile.MapLayoutCount is int layoutCount) {
            var layoutReference = references[HardcodeTablesModel.MapLayoutTable];
            if (layoutReference != null) {
               var currentTable = ITableRunExtensions.GetTable(model, HardcodeTablesModel.MapLayoutTable);
               if (currentTable == null || currentTable.Start != layoutAddress || currentTable.ElementCount != layoutCount) {
                  var format = OverrideTrailingCount(layoutReference.Format, layoutCount);
                  UpsertAnchor(anchors, new StoredAnchor(layoutAddress, HardcodeTablesModel.MapLayoutTable, format));
               }
            }
         }

         if (profile.MapNameAddress is int nameAddress && profile.MapNameCount is int nameCount) {
            var nameReference = references[HardcodeTablesModel.MapNameTable];
            if (nameReference != null) {
               var currentTable = ITableRunExtensions.GetTable(model, HardcodeTablesModel.MapNameTable);
               if (currentTable == null || currentTable.Start != nameAddress || currentTable.ElementCount != nameCount) {
                  var format = OverrideTrailingCount(nameReference.Format, nameCount);
                  UpsertAnchor(anchors, new StoredAnchor(nameAddress, HardcodeTablesModel.MapNameTable, format));
               }
            }
         }

         if (profile.AnchorOverrides != null) {
            foreach (var anchor in profile.AnchorOverrides) {
               var currentTable = ITableRunExtensions.GetTable(model, anchor.Name);
               if (currentTable == null || currentTable.Start != anchor.Address) UpsertAnchor(anchors, anchor);
            }
         }
      }

      private static AppliedProfileState? PrepareProfileData(IDataModel model, HackProfile? profile, IList<string> notes) {
         if (profile == null) return null;
         if (profile.Id == HeartNSoul.Id) return PrepareHeartNSoulData(model, notes);
         if (profile.SparseLayoutAddress is int layoutAddress && profile.SparseLayoutCount is int layoutCount) {
            var repairedCount = SanitizeSparseLayoutPointerTable(model, layoutAddress, layoutCount);
            if (repairedCount > 0) notes.Add($"layout-sanitize={repairedCount}");
         }
         return null;
      }

      private static AppliedProfileState PrepareHeartNSoulData(IDataModel model, IList<string> notes) {
         var raw = model.RawData;
         var fallbackHeader = FindHeartNSoulFallbackHeader(raw);
         WriteHeartNSoulSyntheticBanks(raw, fallbackHeader);

         var names = ReadHeartNSoulMapNames(model);
         var knownMaps = new List<KnownMapEntry>();
         var validMapIds = new HashSet<int>();
         for (int bank = 0; bank < HeartNSoulBankCounts.Length; bank++) {
            var bankStart = model.ReadPointer(HeartNSoulNativeBankTable + bank * 4);
            for (int map = 0; map < HeartNSoulBankCounts[bank]; map++) {
               var headerPointer = BitConverter.ToInt32(raw, bankStart + map * 4);
               if (!TryReadHeartNSoulRegionSection(raw, headerPointer, names.Count, out var regionSection)) continue;
               validMapIds.Add(bank * 1000 + map);
               var displayName = names[regionSection];
               if (string.IsNullOrWhiteSpace(displayName)) displayName = $"Map {bank}-{map}";
               knownMaps.Add(new KnownMapEntry(bank, map, $"{displayName}.{bank}-{map}"));
            }
         }

         notes.Add($"hns-valid-maps={knownMaps.Count}");
         return new AppliedProfileState(HeartNSoul.Id, validMapIds, knownMaps);
      }

      private static bool IsHeartNSoul(IDataModel model) {
         if (model == null) return false;
         if (AppliedProfiles.TryGetValue(model, out var state) && state.Id == HeartNSoul.Id) return true;
         if (model.GetGameCode() != HardcodeTablesModel.Emerald) return false;
         if (ITableRunExtensions.GetTable(model, HardcodeTablesModel.MapBankTable) is { Start: HeartNSoulSyntheticBankTable }) return true;
         if (ITableRunExtensions.GetTable(model, HardcodeTablesModel.MapLayoutTable) is { Start: HeartNSoulLayoutTable }) return true;
         if (LooksLikeHeartNSoul(model)) return true;
         return false;
      }

      private static bool LooksLikeHeartNSoul(IDataModel model) {
         if (model == null || model.GetGameCode() != HardcodeTablesModel.Emerald) return false;
         return HardcodeTablesModel.GetIsHeartNSoul(model.RawData);
      }

      private static bool LooksLikeRadicalRed(IDataModel model) {
         if (model == null || model.GetGameCode() != HardcodeTablesModel.FireRed) return false;
         var raw = model.RawData;
         if (!IsRomPointerTable(raw, RadicalRedMapBankTable, 4)) return false;
         if (!IsRomPointerTable(raw, RadicalRedMapNameTable, 4, requireIncreasing: true)) return false;
         if (!IsRomPointerTable(raw, RadicalRedLayoutTable, 4, requireIncreasing: true)) return false;
         if (!IsValidLayoutPointer(raw, ReadInt32(raw, RadicalRedLayoutTable))) return false;
         if (!IsRomPointer(raw, ReadInt32(raw, RadicalRedFirstPersonViewTable + 4))) return false;
         return true;
      }

      private static bool LooksLikeMapBankProfile(IDataModel model, HackProfile profile) {
         if (model == null || profile == null) return false;
         if (model.GetGameCode() != profile.ReferenceCode) return false;
         if (profile.MapBankAddress is not int bankAddress || profile.MapBankCount is not int bankCount) return false;
         if (bankCount <= 0 || bankAddress < 0 || bankAddress + bankCount * 4 > model.Count) return false;

         var raw = model.RawData;
         var validHeaders = 0;
         var banksToCheck = Math.Min(bankCount, 8);
         for (int i = 0; i < banksToCheck; i++) {
            var bankPointer = ReadInt32(raw, bankAddress + i * 4);
            if (!IsRomPointer(raw, bankPointer)) return false;

            var bankLocal = bankPointer - RomBase;
            if (bankLocal + 4 > raw.Length) return false;
            var headerPointer = ReadInt32(raw, bankLocal);
            if (TryReadGenericMapHeader(raw, headerPointer)) validHeaders++;
         }

         return validHeaders >= Math.Min(3, banksToCheck);
      }

      private static bool LooksLikeSparseLayoutProfile(IDataModel model, HackProfile profile) {
         if (model == null || profile == null) return false;
         if (model.GetGameCode() != profile.ReferenceCode) return false;
         if (profile.SparseLayoutAddress is not int layoutAddress || profile.SparseLayoutCount is not int layoutCount) return false;
         if (layoutCount <= 0 || layoutAddress < 0 || layoutAddress + layoutCount * 4 > model.Count) return false;

         var raw = model.RawData;
         var validLayouts = 0;
         var entriesToCheck = Math.Min(layoutCount, 64);
         for (int i = 0; i < entriesToCheck; i++) {
            var pointer = ReadInt32(raw, layoutAddress + i * 4);
            if (pointer == 0 || pointer == Pointer.NULL) continue;
            if (IsValidLayoutPointer(raw, pointer)) validLayouts++;
         }

         return validLayouts >= 8;
      }

      private static bool TryReadGenericMapHeader(byte[] raw, int headerPointer) {
         var headerLocal = headerPointer - RomBase;
         if (headerPointer < RomBase || !headerLocal.InRange(0, raw.Length - 28)) return false;

         var layoutPointer = ReadInt32(raw, headerLocal);
         if (!IsValidLayoutPointer(raw, layoutPointer)) return false;

         var eventsPointer = ReadInt32(raw, headerLocal + 4);
         if (!IsOptionalRomPointer(raw, eventsPointer)) return false;

         var mapScriptsPointer = ReadInt32(raw, headerLocal + 8);
         if (!IsOptionalRomPointer(raw, mapScriptsPointer, allowThumb: true)) return false;

         var connectionPointer = ReadInt32(raw, headerLocal + 12);
         if (!IsOptionalRomPointer(raw, connectionPointer)) return false;

         return true;
      }

      private static void WriteHeartNSoulSyntheticBanks(byte[] raw, int fallbackHeaderPointer = 0) {
         var cursor = HeartNSoulSyntheticBankTable + HeartNSoulBankCounts.Length * 4;
         for (int bank = 0; bank < HeartNSoulBankCounts.Length; bank++) {
            BitConverter.GetBytes(cursor + RomBase).CopyTo(raw, HeartNSoulSyntheticBankTable + bank * 4);
            var bankStart = BitConverter.ToInt32(raw, HeartNSoulNativeBankTable + bank * 4) - RomBase;
            for (int map = 0; map < HeartNSoulBankCounts[bank]; map++) {
               var headerPointer = BitConverter.ToInt32(raw, bankStart + map * 4);
               if (!TryReadHeartNSoulRegionSection(raw, headerPointer, HeartNSoulMapNameCount, out _)) headerPointer = fallbackHeaderPointer;
               BitConverter.GetBytes(headerPointer).CopyTo(raw, cursor);
               cursor += 4;
            }

            BitConverter.GetBytes(0).CopyTo(raw, cursor);
            cursor += 4;
         }

         if (cursor + 4 <= raw.Length) raw.AsSpan(cursor, 4).Clear();
      }

      private static int FindHeartNSoulFallbackHeader(byte[] raw) {
         for (int bank = 0; bank < HeartNSoulBankCounts.Length; bank++) {
            var bankStart = BitConverter.ToInt32(raw, HeartNSoulNativeBankTable + bank * 4) - RomBase;
            for (int map = 0; map < HeartNSoulBankCounts[bank]; map++) {
               var headerPointer = BitConverter.ToInt32(raw, bankStart + map * 4);
               if (TryReadHeartNSoulRegionSection(raw, headerPointer, HeartNSoulMapNameCount, out _)) return headerPointer;
            }
         }

         return 0;
      }

      private static List<string> ReadHeartNSoulMapNames(IDataModel model) {
         var results = new List<string>(HeartNSoulMapNameCount);
         for (int i = 0; i < HeartNSoulMapNameCount; i++) {
            var local = model.ReadPointer(HeartNSoulMapNameTable + i * 8 + 4);
            if (!local.InRange(0, model.Count)) {
               results.Add(string.Empty);
               continue;
            }

            var length = PCSString.ReadString(model, local, true, 64);
            var name = model.TextConverter.Convert(model, local, length)?.Replace(Environment.NewLine, " ").Trim('"', ' ') ?? string.Empty;
            results.Add(name);
         }

         return results;
      }

      private static bool TryReadHeartNSoulRegionSection(byte[] raw, int headerPointer, int nameCount, out int regionSection) {
         regionSection = -1;
         if (!TryReadHeartNSoulHeader(raw, headerPointer, out var headerLocal)) return false;
         regionSection = raw[headerLocal + 20];
         return regionSection >= 0 && regionSection < nameCount;
      }

      private static bool TryReadHeartNSoulHeader(byte[] raw, int headerPointer, out int headerLocal) {
         headerLocal = headerPointer - RomBase;
         if (headerPointer < RomBase || !headerLocal.InRange(0, raw.Length - 28)) return false;

         var layoutPointer = BitConverter.ToInt32(raw, headerLocal);
         var layoutLocal = layoutPointer - RomBase;
         if (layoutPointer < RomBase || !layoutLocal.InRange(0, raw.Length - 24)) return false;

         var width = BitConverter.ToInt32(raw, layoutLocal);
         var height = BitConverter.ToInt32(raw, layoutLocal + 4);
         if (width <= 0 || width > 400 || height <= 0 || height > 400) return false;

         var eventsPointer = BitConverter.ToInt32(raw, headerLocal + 4);
         if (!IsOptionalRomPointer(raw, eventsPointer)) return false;

         var mapScriptsPointer = BitConverter.ToInt32(raw, headerLocal + 8);
         if (!IsOptionalRomPointer(raw, mapScriptsPointer, allowThumb: true)) return false;

         var connectionPointer = BitConverter.ToInt32(raw, headerLocal + 12);
         if (!IsOptionalRomPointer(raw, connectionPointer)) return false;

         return true;
      }

      private static bool IsOptionalRomPointer(byte[] raw, int pointer, bool allowThumb = false) {
         if (pointer == 0 || pointer == Pointer.NULL) return true;
         if (allowThumb) pointer &= ~1;
         var local = pointer - RomBase;
         return pointer >= RomBase && local.InRange(0, raw.Length);
      }

      private static bool IsRomPointerTable(IReadOnlyList<byte> data, int address, int count, bool requireIncreasing = false) {
         var previous = -1;
         for (int i = 0; i < count; i++) {
            var pointer = ReadInt32(data, address + i * 4);
            if (!IsRomPointer(data, pointer)) return false;
            if (requireIncreasing && pointer <= previous) return false;
            previous = pointer;
         }

         return true;
      }

      private static bool IsRomPointer(IReadOnlyList<byte> data, int pointer) {
         var local = pointer - RomBase;
         return pointer >= RomBase && local >= 0 && local < data.Count;
      }

      private static int ReadInt32(IReadOnlyList<byte> data, int address) {
         if (address < 0 || address + 4 > data.Count) return 0;
         return data[address] | (data[address + 1] << 8) | (data[address + 2] << 16) | (data[address + 3] << 24);
      }

      private static int SanitizeSparseLayoutPointerTable(IDataModel model, int layoutAddress, int layoutCount) {
         if (layoutAddress < 0 || layoutAddress + layoutCount * 4 > model.Count) return 0;

         var usedLayoutIds = CollectUsedLayoutIds(model);
         var fallbackPointer = Pointer.NULL;
         var raw = model.RawData;
         var repaired = 0;

         for (int i = 0; i < layoutCount; i++) {
            var entryAddress = layoutAddress + (i * 4);
            var pointer = BitConverter.ToInt32(raw, entryAddress);
            if (IsValidLayoutPointer(raw, pointer)) {
               if (fallbackPointer == Pointer.NULL) fallbackPointer = pointer;
               continue;
            }

            var layoutId = i + 1;
            var replacement = usedLayoutIds.Contains(layoutId) && fallbackPointer != Pointer.NULL ? fallbackPointer : 0;
            if (pointer == replacement) continue;
            BitConverter.GetBytes(replacement).CopyTo(raw, entryAddress);
            repaired += 1;
         }

         if (repaired > 0) model.ClearCacheScope();
         return repaired;
      }

      private static HashSet<int> CollectUsedLayoutIds(IDataModel model) {
         var results = new HashSet<int>();
         using (ModelCacheScope.CreateScope(model)) {
            var allMaps = AllMapsModel.Create(model);
            for (int group = 0; group < allMaps.Count; group++) {
               var bank = allMaps[group];
               if (bank == null) continue;
               for (int map = 0; map < bank.Count; map++) {
                  var currentMap = bank[map];
                  if (currentMap == null) continue;
                  if (!currentMap.Element.TryGetValue("layoutID", out int layoutId)) continue;
                  if (layoutId <= 0 || layoutId == 0xFFFF) continue;
                  results.Add(layoutId);
               }
            }
         }
         return results;
      }

      private static bool IsValidLayoutPointer(IReadOnlyList<byte> data, int pointer) {
         if (pointer == 0) return true;
         if (pointer < 0x08000000) return false;
         var local = pointer - 0x08000000;
         if (local < 0 || local + 16 >= data.Count) return false;

         var width = BitConverter.ToInt32(data.Skip(local).Take(4).ToArray(), 0);
         var height = BitConverter.ToInt32(data.Skip(local + 4).Take(4).ToArray(), 0);
         return width > 0 && width < 500 && height > 0 && height < 500;
      }

      private static void ApplyGotoShortcutOverride(IDataModel model, HackProfile? profile) {
         if (profile?.MapShortcutImage == null || profile.MapShortcutDestination == null) return;

         var shortcut = model.GotoShortcuts.FirstOrDefault(existing => existing.DisplayText == "Maps");
         var index = model.GotoShortcuts.IndexOf(shortcut);
         if (index < 0) return;

         model.UpdateGotoShortcut(index, new GotoShortcutModel(profile.MapShortcutImage, profile.MapShortcutDestination, "Maps"));
      }

      private static bool TryGetReferenceDestination(IDataModel model, ReferenceTable reference, out int destination) {
         destination = -1;
         if (reference == null) return false;
         if (reference.Address < 0 || reference.Address + 4 > model.Count) return false;
         destination = model.ReadPointer(reference.Address) - reference.Offset;
         return destination.InRange(0, model.Count);
      }

      private static void UpsertAnchor(IList<StoredAnchor> anchors, StoredAnchor replacement) {
         for (int i = anchors.Count - 1; i >= 0; i--) {
            if (anchors[i].Name == replacement.Name) anchors.RemoveAt(i);
         }
         anchors.Add(replacement);
      }

      private static string OverrideTrailingCount(string format, int count) {
         if (string.IsNullOrEmpty(format) || count <= 0) return format;
         return Regex.Replace(format, @"\]\d+$", $"]{count}");
      }
   }
}
