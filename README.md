# Wanba Warriors Rollback

Unofficial rollback netcode for **1v1 and 2v2 online matches** in Wanba Warriors (Steam, Windows).

**Early test release (0.2.0).** It has been tested between two (1v1) or four (2v2) copies of the game on one PC with simulated lag and packet loss. It has not yet been tested between different PCs over Steam. Please report problems.

## Install
1. Download `WanbaRollbackSetup.exe` from Releases and run it. It is not signed, so Windows may show a warning.
2. Check the game folder and click **Install**.
3. Start the game from Steam, make a room and play.

Everyone needs the same version. In the game's own rooms, if one player lacks the mod, or someone is spectating, the game is meant to use its normal netcode. `BepInEx\LogOutput.log` says `[Rollback] rollback match` when rollback is active.

## 2v2 and custom stats
1. In the main menu press **F8** and click **Create room**.
2. Invite friends. They accept the Steam invite, pick a fighter and click **Ready**.
3. The host picks **1v1** or **2v2** and can change every player's health, damage, weapon speed, stamina, energy regen and ultimate gain, or give endless energy or stamina.
4. The host clicks **Start match**.

In 2v2 each player controls one fighter and all four fight at once. A player who drops out is knocked out after about 10 seconds; if the host drops out, the match ends.

To remove the mod, run the installer again and click **Uninstall**.

## Known limits
- Free-for-all is planned, not included.
- Friendly fire is on for weapons in 2v2.
- The host has the final say on hits, so other players can sometimes see a small correction.
- At around 300 ms ping the game pauses often to wait for inputs.

## What it changes
It loads through [BepInEx](https://github.com/BepInEx/BepInEx) and changes no game files. The game normally refuses to start when unknown files are in its folder; the mod skips that check in memory. Steam's ownership check is untouched.

## Building
Copy the game to `game/`, install BepInEx 5 (x64) and unstripped corlibs there, then run `dotnet build -c Release` in `src/Rollback`. The installer embeds `dist/WanbaRollback.zip`, which holds the files to place in the game folder.

No game files or game code are included. Not affiliated with the game's developer or publisher.
