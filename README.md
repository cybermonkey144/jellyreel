# Jellyreel

**Wrapped for your movies and shows.** A year in review plugin for Jellyfin.

Jellyreel builds an animated recap of what each signed-in user watched, plus a server-wide recap, from your own server's playback history.

Requires **Jellyfin 10.11 or later** and the **Playback Reporting** plugin. The catalog offers the build that matches your server.

## Install

1. In Jellyfin, open **Dashboard → Plugins → Repositories** and add:
   - **Name:** `Jellyreel`
   - **URL:** `https://raw.githubusercontent.com/cybermonkey144/jellyreel/main/manifest.json`
2. Install **Jellyreel** from the plugin catalog.
3. Restart Jellyfin.

Signed-in users then see **Jellyreel** next to Home and Favorites (on phones, in the menu). It is a web client feature; native apps do not show it.

### Upgrading from the "Wrapped" plugin

Uninstall **Wrapped** first, then install Jellyreel and restart. With both installed, they conflict and the recap fails to load. Your settings and privacy opt-outs are kept.

## Settings

By default the recap covers this year, using the server's time zone. If your server runs in Docker, set the `TZ` environment variable. Admins can change the date window, the minimum play length, the long-play cap and how other users appear (hidden by default).

## Privacy

Statistics are computed on your server. Two things reach outside it:

- The recap page loads a font from Google Fonts.
- Missing posters may be looked up through Jellyfin's metadata providers, with images loaded from TMDB.

## Build

Needs Docker, `zip` and Python 3.

```bash
./build.sh                        # Jellyfin 12.4 DLL into dev/plugin/
./build.sh 10.11                  # Jellyfin 10.11 DLL into dev/plugin-10.11/
docker compose up -d              # test server on http://localhost:8097
./package.sh                      # both release zips in dist/
```

## License

[GPL-3.0](LICENSE). Jellyreel is not affiliated with Spotify or the Jellyfin project.
