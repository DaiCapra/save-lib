# save-lib

[![Tests](https://github.com/DaiCapra/save-lib/actions/workflows/tests.yml/badge.svg?branch=master)](https://github.com/DaiCapra/save-lib/actions/workflows/tests.yml)

Save slots for games: transactional writes with crash recovery, background saving, rotating slots and autosaves.

```
git submodule add https://github.com/DaiCapra/save-lib lib/save-lib
```

Then reference `lib/save-lib/src/Artmann.Saves/Artmann.Saves.csproj`.

```csharp
using Artmann.Saves;

var world = new World { Day = 3 };
var saves = SaveGames.Json("saves", () => world, loaded => world = loaded);

await saves.SaveAsync("slot-1");   // captured now, written in the background
await saves.Load("slot-1");

foreach (var slot in saves.List())
{
    Console.WriteLine($"{slot.Name} saved {slot.Metadata?.SavedAt}");
}

// Optional autosaves: call both once per frame.
var autosaves = new AutosaveSchedule(saves) { AutosaveMinutes = 5 };
saves.Update();
autosaves.Update(deltaSeconds, worldIsRunning: true);

public class World
{
    public int Day { get; set; }
}
```

For your own file formats, screenshots or metadata, implement `ISaveSource` and pass it to `new SaveGames<TState, TMeta>(source, options)`.
