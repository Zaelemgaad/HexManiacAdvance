using HavenSoft.HexManiac.Core.Models.Map;
using System;
using System.Collections.Generic;
using System.Linq;

namespace HavenSoft.HexManiac.Core.ViewModels.Map {
   public static class MapSelectionHeuristics {
      public static bool IsUsableMap(MapModel map) {
         if (map?.Element == null) return false;
         if (map.Group >= 0 && map.Map >= 0 && !HackMapCompatibility.IsKnownGoodMap(map.Element.Model, map.Group, map.Map)) return false;

         var layout = map.Layout;
         if (layout?.Element == null) return false;

         var width = layout.Width;
         var height = layout.Height;
         if (width <= 0 || height <= 0) return false;
         if (width > 512 || height > 512) return false;

         var dataLength = map.Element.Model.Count;
         if (!IsLikelyRomAddress(layout.Element.Start, dataLength)) return false;

         int primaryAddress, secondaryAddress;
         try {
            primaryAddress = layout.Element.GetAddress("blockdata1");
            secondaryAddress = layout.Element.GetAddress("blockdata2");
         } catch {
            return false;
         }

         if (!IsLikelyRomAddress(primaryAddress, dataLength)) return false;
         if (!IsLikelyRomAddress(secondaryAddress, dataLength)) return false;

         return true;
      }

      public static MapModel ChooseBestMap(IEnumerable<MapModel> candidates) {
         return candidates?
            .Where(IsUsableMap)
            .OrderByDescending(GetScore)
            .ThenBy(candidate => candidate.Group)
            .ThenBy(candidate => candidate.Map)
            .FirstOrDefault();
      }

      public static int GetScore(MapModel map) {
         if (map == null) return int.MinValue;
         if (!IsUsableMap(map)) return int.MinValue + 1;

         var width = Math.Max(0, map.Layout?.Width ?? 0);
         var height = Math.Max(0, map.Layout?.Height ?? 0);
         if (width == 0 || height == 0) return int.MinValue + 1;

         var area = width * height;
         var score = Math.Min(area, 1_000_000);

         if (TryGetValue(map, "showMapName", out var showMapName) && showMapName > 0) score += 125_000;
         if (TryGetValue(map, "allowBiking", out var allowBiking) && allowBiking > 0) score += 50_000;
         if (TryGetValue(map, "allowRunning", out var allowRunning) && allowRunning > 0) score += 20_000;

         var connectionCount = SafeConnectionCount(map);
         score += Math.Min(connectionCount, 8) * 60_000;

         if (width >= 20) score += 30_000;
         if (height >= 20) score += 30_000;
         if (area >= 600) score += 40_000;
         if (area <= 200) score -= 40_000;
         if (width <= 14 && height <= 14) score -= 25_000;

         return score;
      }

      private static bool TryGetValue(MapModel map, string fieldName, out int value) {
         value = 0;
         return map.Element != null && map.Element.TryGetValue(fieldName, out value);
      }

      private static int SafeConnectionCount(MapModel map) {
         try {
            if (map.Element == null) return 0;
            if (!map.Element.TryGetSubTable("connections", out var outerTable)) return 0;
            if (outerTable.Count == 0) return 0;
            if (!outerTable[0].TryGetSubTable("connections", out var innerTable)) return 0;
            return innerTable.Count;
         } catch {
            return 0;
         }
      }

      private static bool IsLikelyRomAddress(int address, int dataLength) {
         return address >= 0 && address < dataLength;
      }
   }
}
