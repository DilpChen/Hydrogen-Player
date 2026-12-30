# Now Playing File sample plugin

This sample subscribes to plugin track and playback events and writes the latest state to `now-playing.txt` in its own data directory.

Build it from `Source`:

```powershell
dotnet build .\plugins\NowPlayingFilePlugin\NowPlayingFilePlugin.csproj -c Release
```

In Plugins, install `plugins/NowPlayingFilePlugin/obj/bundles/Release/NowPlayingFilePlugin.hpplugin` from a file. Enable it, play a track and open the extension folder. The default `Compact` setting writes a single line with the title and artist. Turn this setting off to include the album, local file path, playback state, position and duration on playback events.
