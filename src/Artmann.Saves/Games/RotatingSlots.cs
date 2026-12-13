using System;
using System.Collections.Generic;
using System.Globalization;

namespace Artmann.Saves
{
    // Picks the slot for a rotating save (quicksave-1..N, autosave-1..N): the first empty one, else the oldest. So
    // writes cycle 1, 2 .. N, 1 and never land on the newest save.
    public sealed class RotatingSlots
    {
        private readonly Func<IEnumerable<(string Name, string SavedAt)>> _saves;

        // saves lists the name and savedAt of each save that rotation chooses among.
        public RotatingSlots(Func<IEnumerable<(string Name, string SavedAt)>> saves)
        {
            _saves = saves ?? throw new ArgumentNullException(nameof(saves));
        }

        // Over the current group of a SaveGames.
        public RotatingSlots(ISaveGames games)
        {
            if (games == null)
            {
                throw new ArgumentNullException(nameof(games));
            }

            _saves = games.ListDates;
        }

        public string Next(string prefix, int slotCount)
        {
            var savedAt = new Dictionary<int, DateTimeOffset>();
            foreach (var save in _saves())
            {
                // First wins: hand-made folders like "quicksave-01" are the same slot as "quicksave-1".
                if (TryParseSlot(save.Name, prefix, slotCount, out var slot) && !savedAt.ContainsKey(slot))
                {
                    savedAt[slot] = ParseDate(save.SavedAt);
                }
            }

            return prefix + PickSlot(savedAt, slotCount);
        }

        public static bool TryParseSlot(string name, string prefix, int slotCount, out int slot)
        {
            slot = 0;
            if (string.IsNullOrEmpty(name) || !name.StartsWith(prefix, StringComparison.Ordinal))
            {
                return false;
            }

            return int.TryParse(name.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out slot)
                && slot >= 1
                && slot <= slotCount;
        }

        // A missing or broken date counts as the oldest.
        public static DateTimeOffset ParseDate(string iso)
        {
            return DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : DateTimeOffset.MinValue;
        }

        private static int PickSlot(Dictionary<int, DateTimeOffset> savedAt, int slotCount)
        {
            for (var slot = 1; slot <= slotCount; slot++)
            {
                if (!savedAt.ContainsKey(slot))
                {
                    return slot;
                }
            }

            var oldest = 1;
            foreach (var pair in savedAt)
            {
                if (pair.Value < savedAt[oldest])
                {
                    oldest = pair.Key;
                }
            }

            return oldest;
        }
    }
}
