using System;
using System.Collections.Generic;
using System.Linq;

namespace HavenSoft.HexManiac.Core.ViewModels.Map {
   public record BankAtlasEntry(
      int Group,
      int Map,
      BlockMapViewModel ViewModel,
      int PixelX,
      int PixelY,
      int PixelWidth,
      int PixelHeight,
      int ZIndex,
      bool Locked = false
   ) {
      public int Left => PixelX;
      public int Top => PixelY;
      public int Right => PixelX + PixelWidth;
      public int Bottom => PixelY + PixelHeight;
      public int MapID => Group * 1000 + Map;

      public bool Contains(int pixelX, int pixelY) =>
         pixelX >= Left && pixelX < Right &&
         pixelY >= Top && pixelY < Bottom;

      public bool Intersects(int left, int top, int right, int bottom) =>
         !(Right <= left || Bottom <= top || Left >= right || Top >= bottom);
   }

   /// <summary>
   /// Minimal bank-wide placement model for composing many editable maps on one canvas.
   /// This does not replace HMA's single-map editor; it is the first building block for
   /// a future whole-bank editor that can reuse real BlockMapViewModel instances.
   /// </summary>
   public class BankAtlasModel {
      private readonly Dictionary<int, BankAtlasEntry> entries = new();

      public int Group { get; }

      public IReadOnlyList<BankAtlasEntry> Entries =>
         entries.Values
            .OrderBy(entry => entry.ZIndex)
            .ThenBy(entry => entry.Map)
            .ToList();

      public BankAtlasModel(int group) => Group = group;

      public BankAtlasModel(int group, IEnumerable<BlockMapViewModel> maps) : this(group) {
         foreach (var map in maps) Upsert(map);
      }

      public void Upsert(BlockMapViewModel map, bool locked = false) {
         if (map == null) return;

         var (group, mapNumber) = SplitMapID(map.MapID);
         if (group != Group) return;

         entries[map.MapID] = new BankAtlasEntry(
            group,
            mapNumber,
            map,
            map.LeftEdge,
            map.TopEdge,
            map.PixelWidth,
            map.PixelHeight,
            map.ZIndex,
            locked
         );
      }

      public bool Remove(int mapID) => entries.Remove(mapID);

      public bool Move(int mapID, int pixelX, int pixelY) {
         if (!entries.TryGetValue(mapID, out var entry)) return false;
         entries[mapID] = entry with { PixelX = pixelX, PixelY = pixelY };
         return true;
      }

      public bool TryGet(int mapID, out BankAtlasEntry entry) => entries.TryGetValue(mapID, out entry);

      public bool TryGetMapAt(int pixelX, int pixelY, out BankAtlasEntry entry) {
         foreach (var candidate in entries.Values.OrderByDescending(item => item.ZIndex).ThenByDescending(item => item.Map)) {
            if (!candidate.Contains(pixelX, pixelY)) continue;
            entry = candidate;
            return true;
         }

         entry = null;
         return false;
      }

      public IReadOnlyList<BankAtlasEntry> GetVisible(int left, int top, int right, int bottom) =>
         entries.Values
            .Where(entry => entry.Intersects(left, top, right, bottom))
            .OrderBy(entry => entry.ZIndex)
            .ThenBy(entry => entry.Map)
            .ToList();

      public static (int Group, int Map) SplitMapID(int mapID) => (mapID / 1000, mapID % 1000);
   }
}
