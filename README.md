# Wanba Warriors Rollback

Unofficial rollback netcode for **1v1 online matches** in Wanba Warriors (Steam, Windows).

**Early test release (0.1.0).** It has been tested between two copies of the game on one PC with simulated lag and packet loss. It has not yet been tested between two PCs over Steam. Please report problems.

## Install
1. Download `WanbaRollbackSetup.exe` from Releases and run it. It is not signed, so Windows may show a warning.
2. Check the game folder and click **Install**.
3. Start the game from Steam, make a room and play.

Both players need the same version. If one player lacks the mod, or someone is spectating, the game is meant to use its normal netcode. `BepInEx\LogOutput.log` says `[Rollback] rollback match` when rollback is active.

To remove the mod, run the installer again and click **Uninstall**.

## Known limits
- Two players only. 2v2 and free-for-all are planned.
- The host has the final say on hits, so the guest can sometimes see a small correction.
- At around 300 ms ping the game pauses often to wait for inputs.

## What it changes
It loads through [BepInEx](https://github.com/BepInEx/BepInEx) and changes no game files. The game normally refuses to start when unknown files are in its folder; the mod skips that check in memory. Steam's ownership check is untouched.

## Building
Copy the game to `game/`, install BepInEx 5 (x64) and unstripped corlibs there, then run `dotnet build -c Release` in `src/Rollback`. The installer embeds `dist/WanbaRollback.zip`, which holds the files to place in the game folder.

No game files or game code are included. Not affiliated with the game's developer or publisher.
