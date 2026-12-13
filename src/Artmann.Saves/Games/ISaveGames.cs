using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Artmann.Saves
{
    // What RotatingSlots and AutosaveSchedule need of a SaveGames, without its type parameters.
    public interface ISaveGames
    {
        bool IsSaving { get; }

        bool Save(string name);

        // onSaved gets the save's report before the task completes (see SaveGames.SaveAsync).
        Task<bool> SaveAsync(string name, Action<SaveReport> onSaved = null);

        void WaitForPendingSave();

        // Name and SavedAt of each save in the current group, as List shows them. SavedAt is null without metadata.
        IEnumerable<(string Name, string SavedAt)> ListDates();
    }
}
