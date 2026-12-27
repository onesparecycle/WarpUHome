# WarpU Home game library for Windows 11

Run WarpU Home once to create the game list. After finishing any active game, open **WarpULibrary.exe** as the same Windows user. Tick installed Steam titles or choose a trusted local EXE. Review the list and confirm. Reopen this PC on the client to refresh the list. All paired devices can launch these entries with your Windows account. This is a shared list and provides no child account isolation.

The importer reads Steam's current-user SteamPath and local fixed-drive libraries, installed app manifests and their install folders. Steam may list tools as well as games. Only decimal app IDs become Steam launch links. It accepts a fully qualified local game executable without command arguments. Some special characters are unsupported. It never downloads software or starts the selected files during import.

The installed host's default list lives at `%LOCALAPPDATA%\WarpU Home\config\apps.json`. Every successful import preserves the previous list in a separate `apps.json.<unique-id>.bak` file beside it. To undo, stop WarpU Home, copy the current list to a safe place, and restore the appropriate backup as apps.json. Keep backups private. The importer refuses a custom file_apps setting, ambiguous lists, duplicate names or commands, and changes detected during review. Avoid editing the list concurrently.

Run `./build.ps1` on Windows to compile and run temporary-fixture tests. These check discovery, command construction, import, backups, rejected changes, and selection. Verify actual Steam launches, controller navigation, game exit and reconnection on a gaming PC separately.
