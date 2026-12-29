# Playback Insights

Playback Insights records play counts, listening time, and recent play history for Hydrogen Player.

## Install

Build the plugin from `Source`:

```powershell
dotnet build .\plugins\PlaybackInsights\PlaybackInsights.csproj -c Release
```

Open Plugins and choose the local package in `plugins/PlaybackInsights/obj/bundles/Release/PlaybackInsights.hpplugin`, then enable it. The bundled copy is also available in the offline catalog. Change the play threshold and recent history limit in the extension details. The limit applies to `stats.json`. The separate JSONL log keeps its full history.

## Settings

The plugin stores settings in its own `settings.json`:

```json
{
  "MinimumPlaySeconds": 5,
  "HistoryLimit": 500
}
```

- `MinimumPlaySeconds`: listening time required before a play is counted.
- `HistoryLimit`: maximum number of entries kept in `stats.json`.

## Output

- `stats.json`: per-track play counts and listening time.
- `play-history.jsonl`: append-only play history.
- `summary.txt`: human-readable totals and top tracks.
- `plugin.log`: plugin lifecycle and errors.
