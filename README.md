# CTime

PC lock and billing for computer clubs on Windows 11. One admin laptop runs the **server** with the admin panel, every gaming PC runs
the **client**, and both are on the same local network. It works without internet; only updates and the download of Visual C++ / DirectX need it.

**[Download CTime-Setup.exe](https://github.com/Mypatoff/CTime/releases/latest)**: one setup file for the server and for the gaming PCs.

## What it does

- **Lock screen and timer:** a PC is locked until staff start a session, prepaid or paid at the end, with your own tariffs. The player sees the time, never the price.
- **Admin panel:** every PC as a coloured card (free, playing, limit reached, off, repair), start / stop / move sessions, turn PCs on, restart and shut them down.
- **Game screen:** players see only the games instead of the Windows desktop. Browsers, Windows settings and downloaded programs are closed.
  Launchers that log in through a browser get a window of their own that stays on that page's site.
- **Send games:** put a game on one PC and copy it to all the others with its desktop icon, and install Visual C++ and DirectX everywhere at once.
- **Bar:** sell drinks and snacks, on credit too, or add them to a player's bill.
- **Shifts, staff and reports:** a staff login that cannot open the settings, working shifts, reports by shift, day, week, month or any period, with CSV export.
- **Also:** billiard tables and PS5 rooms next to the PCs, ending a frozen game from the admin panel, daily database backup, updates of the server and all
  PCs from the admin panel, in Russian and Uzbek (the players' screens also in English).

The program was called ClubControl before. Its files, folders and startup task still have that name on purpose: PCs that already
have it could not be updated otherwise. `SPEC.md` is the full specification and `CLAUDE.md` has the project rules.

## Installing with CTime-Setup.exe (recommended)

One setup file installs either program. Download `CTime-Setup.exe` from the
[newest release](https://github.com/Mypatoff/CTime/releases/latest) on GitHub (or build it, see below) and copy it to each PC. It needs nothing else installed - .NET is
bundled - and asks for Administrator rights once.

1. Run it and choose the setup type:
   - **Server** - on the admin laptop. Installs to `C:\ClubControl\Server` (the setup proposes it on the
     folder page; change it if you like), a folder your normal Windows user can write to, so that
     "Update server" in the admin panel can replace the program by itself. Adds the
     Start menu entry (and an optional desktop shortcut) named "CTime Server", opens the two
     firewall ports (TCP 5050, UDP 5051, **Private network profile only**) and offers to start it.
   - **Client** - on each gaming PC. Installs to `C:\Program Files\ClubControl\Client` - on purpose a
     folder only an administrator can change, because the client starts with administrator rights at
     logon (a folder anyone can write to would let a player swap its program). It asks which
     Windows account logs on automatically on that PC (the kiosk account from "Configure Windows
     auto-logon" below), then a **short name for the PC** (for example `no23`, at most 32 characters).
     Until you give the PC a number in the admin panel, its card shows this name instead of a dash,
     so many freshly installed PCs can be told apart; later it stays in the card's tooltip and in
     Settings > Computers & Other ("PC name" column). Leave it empty to keep the name a PC already
     has (an update), or to use the Windows computer name on a new one. The name is saved in
     `%ProgramData%\ClubControl\client-name.txt` (edit that file to rename a PC later; the client
     re-reads it within seconds). It creates the "ClubControl Client" startup task for that account,
     the same one `install-client.ps1` makes, and starts it.
2. The per-PC Windows settings below (Wake-on-LAN, Fast Startup, auto-logon) are still done by hand.
3. To update, run a newer `CTime-Setup.exe` over the old install with the same type. It stops
   the running program first and keeps the database. An existing install stays in the folder it is in
   (a server that was installed to `C:\Program Files` by an older setup keeps working, but cannot use
   "Update server"; to move it, uninstall it and install the server again - the database stays).
   (Server and clients can also be updated from the admin panel, see below.)
4. Uninstall from Windows "Apps & features" (or the Start menu entry). It removes the program, the
   startup task and the firewall rules, and **leaves `%ProgramData%\ClubControl` (database, backups,
   logs) untouched**.

For unattended installs the setup accepts the usual Inno Setup switches plus three of its own:
`CTime-Setup.exe /VERYSILENT /TYPE=client /KioskUser="ClubPC1" /PcName="no23"` installs the client for that
auto-logon account and PC name without any questions (add `/NoStart=1` to not start it right away; `/PcName` is optional), and
`/TYPE=server` installs the server (to `C:\ClubControl`; `/DIR="D:\Club"` picks another folder).

To build the setup yourself you need [Inno Setup 6](https://jrsoftware.org/isdl.php) installed, then:

```
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
```

It publishes the programs self-contained and writes `dist\CTime-Setup.exe` (about 100 MB:
it contains the .NET runtime twice). The installer script is `installer/ClubControl.iss`; the
product name and version are at its top, the icon is `assets/ClubControl.ico`.

## Bar (shop)

The main window has two pages, **Computers** and **Bar**. The bar sells drinks and snacks from the same
database, so it is backed up, restored and updated together with the rest. Tick **Unpaid** when selling to
write a sale on credit with a comment; the orange chip at the top lists what is still owed.

To bring over the data of the old ShopKeeper program: Bar > Products > **Import old shop database** and pick its
`shop.db` (it sits next to `ShopKeeper.exe`; use ShopKeeper 1.3 or newer). It works once, on an empty bar,
and makes a copy of `club.db` first.

## Admin and staff

Workers can use the admin panel without the admin password. In **Settings > Staff**, type a login (for example
`kassa`) and a password for the staff, then Save. From then on the login window asks for a **login** and a password:

- The admin logs in with the login **`admin`** and the admin password.
- Staff log in with the staff login and password. They can start, stop and move sessions, add items, sell at the bar
  (and cancel a sale), turn PCs on, restart and shut them down, and open and close the shift. Reports show them only the
  current shift, to hand over its cash.
- Only the admin can open Settings, use Update server and Update client, send games and install Visual C++ / DirectX, change bar products and prices (the Bar's
  Products tab), see reports for days, weeks, months and older shifts, and exit the server from the tray.

The **Log out** button (right end of the toolbar, it shows who is logged in) hides the panel and asks for the next login.
The server keeps running for the gaming PCs meanwhile. To remove the staff account, clear the login in Settings > Staff
and Save. Each login writes a line in the event log.

## Seeing and ending processes on a PC

Right-click a PC card > **Processes**. The window lists what runs on that PC, games and other apps first and biggest first.
Tick "Show background processes" to see everything. Select a frozen game and click **End process** to close it without
restarting the PC. Anything not saved in it is lost. Windows processes and CTime itself are grey and cannot be
ended. Staff can use this too. Each ended process gets a line in the event log.

The gaming PCs need a client build that has this window: use **Update client** once. An older client cannot answer,
and the window says so.

## Game screen (players see only the games)

Instead of the Windows desktop, players get a screen with the games you chose and a small bar (open windows, volume, mouse,
keyboard language, clock). Moving the mouse onto a game selects it and the whole screen takes the colour of its icon; the Play button
or a double-click starts it. Browsers, Windows settings, Task Manager, command windows and folder windows are closed at once, and
so is every program started from Downloads, the desktop, Documents or a USB stick.

**Turn it on for one PC first:**

1. Update the server, then that PC ("Update client").
2. On that PC press **Ctrl+Shift+F12**, enter the unlock password, and check that your games have shortcuts on the desktop.
   Press the keys again to lock it.
3. On the server: Settings > Computers > tick **Game screen** for that PC > Save. The PC restarts by itself once it has been locked
   and unused for half a minute (not in the first 3 minutes after the client started). You can also just restart it.
4. The game screen shows the games that have a shortcut on the desktop. Browsers, Windows' own programs and anything stored in Downloads,
   Documents or on the desktop itself are left out. If that is right, you are done; a game you install later appears by itself too.
   A shortcut to a `.bat` or `.cmd` file works too. It runs without its black window, so one that shows a menu or waits for a key does not
   work: make a shortcut to the game's `.exe` instead. A `.bat` that lies on the desktop itself must be ticked in **Choose games** (step 5).
5. To decide yourself (hide AnyDesk, or add a game that lies in a folder on the desktop): press **Ctrl+Shift+F12** and enter the password.
   The normal Windows desktop opens, and a **Choose games** window. Tick the games, press Save. From then on only your choice counts;
   save with nothing ticked to follow the desktop again.
6. Press **Ctrl+Shift+F12** again and choose Close repair. The game screen is back after a few seconds.

**Repairs, new games, updates:** always through Ctrl+Shift+F12 on that PC, on the lock screen or while a player's session is running. The
session is not touched: its time and price go on as usual. Closing the repair closes the Windows desktop and the programs you opened; the player's
games stay open. Nothing is blocked while the repair is open. Finish installations before you press the keys again. Only if the
desktop does not close by itself, the PC has to restart; while a session is running it asks you first.

**Mouse speed for every new player:** set it in the Windows mouse settings during a repair. What a player changes lasts until the PC
locks.

**Turn it off:** take the tick away. The normal desktop is back after the next restart.

**If a PC only shows a black screen:** wait 30 seconds, the client starts the game screen again. If it stays black, restart the PC. Still
black: when the lock screen is there, use Ctrl+Shift+F12 and the password, that opens the normal desktop. When there is no lock
screen either, the client is not running: press Ctrl+Alt+Del > Task Manager > Run new task, run this in one line, then restart:
`reg delete "HKCU\Software\Microsoft\Windows NT\CurrentVersion\Winlogon" /v Shell /f`
Take the tick away on the server too, or the client turns the game screen on again.

**Launchers that log in through a browser (FACEIT, Epic, Riot, Discord...):** browsers are closed on these PCs, so CTime opens the page in its own
window instead: no address bar, no new tabs, no downloads. It shows only the site the program asked for and the usual logins (Google, Steam,
Apple, Microsoft, Facebook, Discord, VK...); links to other sites do not open. While a full-screen game is in front it waits on the bar.
The login is forgotten when the window closes or the PC locks. In the launcher itself the player still has to log out, or the next player
finds that account.

- A link somebody clicks in Discord opens there too, for example a YouTube video, but the player cannot go on to another site from it.
- When a login does not work, look at the game screen's log (below) for lines with `Not opened:` and send them to the developer.
- FACEIT has to be installed on each PC (its anti-cheat cannot be copied with "Send games"). To put the FACEIT website on the game screen, make a
  desktop shortcut to `https://www.faceit.com` during a repair (right-click the desktop > New > Shortcut); it appears like a game.

**Know this:** Steam's own browser keeps working. If the game screen does not work on a PC, it goes back to the normal desktop by itself and
writes why to `%ProgramData%\ClubControl\client-log.txt`; the admin panel does not show this. The game screen's own log is
`%LocalAppData%\ClubControl\game-screen-log.txt`.

### Test list for the first PC

- [ ] After the tick the PC restarts once and shows the game screen, not the desktop. No second restart follows.
- [ ] The games from the desktop are there by themselves, with icons; no browser, no Windows programs.
- [ ] The name, icon and light change when the mouse moves onto a game; the icons are sharp, also those of old games like CS 1.6.
- [ ] From the last game straight to the Play button: the selected game does not change on the way.
- [ ] The PC number is at the top left and the remaining time at the top right; in a normal window the time becomes the small label again.
- [ ] Steam, a Steam game and CS 1.6 start with the Play button and with a double-click. Sound works. Alt+Tab and the bar's window buttons switch.
- [ ] CS 1.6 > New Game shows its maps. If not: look for "GameTile.Start" in the game screen's log. "used" must be the folder with `hl.exe`, and the
      arguments must contain `-game cstrike` (they are missing when `hl.exe` itself was added in "Choose games" instead of the game's shortcut).
- [ ] A desktop shortcut to a `.bat` file is on the game screen and starts its game; no black window is seen.
- [ ] The bar is hidden in a full-screen game and on the lock screen.
- [ ] Win+D in a full-screen game shows the game screen and the bar; Win+D again brings the game back. The same with CS 1.6. After a repair,
      Win+D works on the real desktop and again on the game screen.
- [ ] Volume, mouse speed, mouse acceleration and keyboard language work. After the session ends, the mouse is back to normal.
- [ ] Chrome or Edge, Settings (Win+I), Task Manager (Ctrl+Shift+Esc) and a program in Downloads close within a second or two.
- [ ] A game that is in a folder on the desktop still runs after it was chosen.
- [ ] Ctrl+Shift+F12 + password: the real desktop with the taskbar opens, and a browser stays open.
- [ ] The same during a running session: the desktop opens, the timer keeps counting, the price on the server is what it would have been.
      The repair stays open for more than a minute (the server repeats the session every 30 seconds).
- [ ] The keys again: the question appears; after "Close repair" the game screen is back without a restart, and the desktop does not come
      back by itself. A program you opened during the repair is gone.
- [ ] The same during a session with a game open: the game still runs and the session goes on.
- [ ] Start a session on the server while the PC is in Repair: it locks for a few seconds, then the session runs on the game screen.
- [ ] "Update client" with the game screen on: the PC keeps working and the game screen comes back.
- [ ] Log the Windows account off and on: the game screen and the lock screen come back.
- [ ] Tick off: the normal desktop is back after a restart. Uninstall during a repair: also after a restart.

Logins through a browser (FACEIT only on a real PC, it does not allow a virtual machine):

- [ ] Log in from every launcher your players use (FACEIT, Epic, Riot, EA, Battle.net, Discord...): Edge or Chrome closes after a second and the CTime
      window opens with that page. After the login the launcher is logged in. Try "Continue with" Google and Steam too.
- [ ] In that window: a link to another site does not open and an orange line says so; right-click, Ctrl+N, Ctrl+P and F12 do nothing; a click on
      your profile picture's upload does not leave a file window open.
- [ ] Send yourself a link to a file (.zip) and to `https://www.google.com` in Discord and click them: nothing is downloaded, and Google does not open.
- [ ] Click such a link, then start a full-screen game within a second: the window does not come up over the game, it is on the bar.
- [ ] The window has a button on the bar, and minimising and closing it works. When the session ends, it is gone, and in the next session the
      page asks for a login again.
- [ ] FACEIT: a match starts, and the anti-cheat is happy with the game screen.

## Send games to other PCs

Install or copy a game on one PC, and CTime copies it to all the others, with its desktop icon. Made for games that work from their
folder (CS 1.6, GTA, NFS and so on). Steam games are better updated by Steam itself.

1. On one PC put every game in its own folder in **`C:\Games`**: `C:\Games\GTA San Andreas\gta_sa.exe`. Make a shortcut on the desktop
   that starts it. Without a shortcut the other PCs get the files but no icon.
   Games already installed in **`C:\Program Files`** or **`C:\Program Files (x86)`** are listed too, marked with that name, and arrive in the
   same place on the other PCs. Windows' own folders, drivers and CTime are left out; other programs there show up too, so tick only games.
   A game that was installed there by its own setup often needs registry entries, which are not copied. Run "Update client" on every PC first.
2. On the server right-click that PC > **Send games to other PCs** (or Settings > Maintenance). Tick the games and the PCs, click Send.
3. A window shows how far every PC is. You can close it: a small label at the top of the main window shows the percentage, and a click on it
   opens the window again.

What it does by itself:
- Only **locked** PCs copy. When a player comes, that PC pauses and goes on afterwards. A PC that is off gets its games when it is on again,
  as long as the server program was not closed in between (after that, send again: what is there is not copied twice).
- PCs that have a game help to send it, so 30 PCs do not take 30 times as long.
- If the game is still running on a PC (the last player left it open), nothing is changed there and the window says so. Restart that PC and send again.
- `C:\Games`, a game's folder and everything in them must be real folders. Links (junctions) to another disk are refused, because a player could misuse them.
- Files with the same size and date are skipped. Files that differ are replaced, also a changed settings file of the game. Nothing is
  deleted. A PC keeps at least 5 GB free, otherwise it does not start copying.
- Windows Defender checks each game before it is sent. If it finds something, CTime asks you; many cracked games are reported, but it can
  also be a real virus, and it would be on every PC. If Defender is off, the window says that the game was not checked.
- The first time a PC sends games, CTime adds one firewall rule on it: "CTime games (TCP 5052)", only for CTime's own client and only for PCs in the
  same network. Uninstalling the client removes it.

**A game does not start on the other PCs?** Then it needs something its own installer would have brought:
- Settings > Maintenance > **Install Visual C++ and DirectX** installs the packages most games need (Visual C++ 2005 to 2022, DirectX June 2010) on the PCs
  you tick, without windows, and only what is missing. The server downloads them once from Microsoft (about 200 MB), so it needs internet the first time.
- Some games also keep things in the registry or in Documents (their key, their settings). CTime does not copy those; such a game has to be
  installed on every PC.

### Test list for sending games

- [ ] Right-click the PC with the games: the list shows them with size and shortcut name.
- [ ] Send a small game to one other PC: it arrives in `C:\Games`, the icon is on the desktop, the game starts. With the game screen on, the game appears there too.
- [ ] Send it again: it is finished almost at once.
- [ ] Start a session on a PC while it copies: "In use, continues later"; the game runs normally. Stop the session: it goes on.
- [ ] Switch a PC off in the middle and on again: it goes on and does not start from zero.
- [ ] The firewall rule "CTime games (TCP 5052)" is on the PC that sent the game.
- [ ] Install Visual C++ and DirectX on one PC: Windows' app list shows them, and a second run says that nothing was missing.
- [ ] Log in as staff: no "Send games" and no Maintenance.

## Building without the setup

```
dotnet publish src/ClubControl.Server/ClubControl.Server.csproj -c Release -r win-x64 --self-contained true -o publish/server
dotnet publish src/ClubControl.Client/ClubControl.Client.csproj -c Release -r win-x64 --self-contained true -o publish/client
dotnet publish src/ClubControl.Shell/ClubControl.Shell.csproj -c Release -r win-x64 --self-contained true -o publish/client
```

The third line is the game screen; it goes into the client's folder. Copy `publish/server` to the admin laptop and `publish/client` to every gaming PC (e.g. with a
USB stick or a shared folder). `scripts/install-server.ps1` / `scripts/install-client.ps1` (and their
double-click launchers `install-server.bat` / `install-client.bat`) are not included in a local
publish output - copy them into the same folder as the matching `.exe` before running them. The
builds are self-contained on purpose: the setup installs them without .NET, so a client updated
with a framework-dependent build would stop starting.

## Version numbers

Each release raises the last number by one: 0.1.0 -> 0.1.1 -> 0.1.2, also when it brings new features. 0.2.0 was an exception, because of
one big new feature (the game screen) and the new name. After it came 0.2.1 and 0.2.2.

The number is in `Directory.Build.props`. Pushing a tag like `v0.2.2` makes the release on GitHub (the tag must match that
number, or the build stops). Clubs are offered an update only when such a release is made, not on every push.

## Updating the server ("Update server" in the admin panel)

Once a server runs a build that has this button, you never need to reinstall it by hand again:

When a newer version has been released, an **Update available** chip appears at the top of the main panel (admin only). The server
asks GitHub once a day; without internet nothing is shown. Nothing is installed until you do it yourself:

1. Click the chip, or open **Settings > Maintenance** and click **⬆ Update server**. It shows the installed and the newest released
   version. (Builds of `main` that are not released yet are only on the "latest" download page, not offered here. A server that runs such a build is never taken back to the older release; it waits for the next one.)
2. Click **Download and update** and enter the admin password. It downloads the server zip and the client
   zip, checks both against the published `SHA256SUMS.txt` (a download that does not match is thrown
   away), and **replaces the client update file** (`ClientUpdate\ClubControl.Client.zip` in the server's own
   folder, see "Updating the client later") with the new client zip. Then the server closes, swaps its own files and starts again by itself in
   about 30 seconds. Log in again.
3. To update the gaming PCs afterwards, use "Update client" as described below - the zip is
   already in place.

Good to know:
- The gaming PCs keep running their sessions while the server restarts and reconnect by themselves.
- The old server files are backed up first. If the new server does not come up (it writes
  `%ProgramData%\ClubControl\server-healthy.flag` once it has started) within 90 seconds, the old build
  is put back. A database upgrade the new build already did is **not** undone - it makes its own backup
  in `Backups` first.
- It only works when the server runs from a folder your Windows user can write to: the setup's default
  `C:\ClubControl\Server`, or the unzipped `ClubControl-Server-win-x64` folder. A server in
  `C:\Program Files` (an older setup put it there) needs administrator rights: use the "Open download
  page" button and run `CTime-Setup.exe` again instead.
- The server needs internet access for this. Anyone who can push to the GitHub repository can ship a build
  this way, so keep the repository's access limited.
- The very first time you still have to put a build with this button on the server by hand.

## Updating the client later ("Update client" in the admin panel)

After the first install, you do not need to walk to every PC again for a client-side bug fix:

1. Publish the client as above (self-contained, so the zip is about 65 MB), zip the **contents** of `publish/client` (not the folder itself -
   `ClubControl.Client.exe` must be at the top level of the zip), and save it as
   `ClubControl.Client.zip`.
2. On the admin laptop, copy that zip to the `ClientUpdate` folder **inside the server's own folder**
   (for example `C:\ClubControl\Server\ClientUpdate\ClubControl.Client.zip`; create the folder if it
   is not there), overwriting whatever was there. "Update server" does this for you. (A server in a
   protected folder such as Program Files cannot write there and keeps using the older place,
   `%ProgramData%\ClubControl\ClientUpdate\ClubControl.Client.zip`; if both exist the newer file is used.)
3. In the admin panel, open **Settings > Maintenance**, click "Update client" and tick the PCs (or right-click
   one or more PCs > "Update client"). Each of them that is online downloads the zip
   from the server, swaps its own files, and restarts itself - no manual copying, no reinstalling
   the Task Scheduler task. (Each start of the client also checks that task and, if it was made by an
   older install, adds the "re-launch every minute" repetition that brings back a client ended in
   Task Manager. It only touches the trigger of the task called `ClubControl Client`, and logs
   to `%ProgramData%\ClubControl\client-log.txt` when it changed something.)

Only online PCs receive the command, same as Shutdown/Restart. Roll out to one or two PCs first
and confirm they come back up correctly before updating the rest - there is no automatic version
check or staged rollout, "Update client" always sends whatever is currently zipped at that path.

Safety nets:
- **Signed:** the server signs the zip's hash for each PC with that PC's own token, and the PC
  refuses anything that doesn't match. A PC that was never configured/provisioned (no token yet)
  is skipped - configure it once in Settings and reinstall its client by hand that first time.
- **Rollback:** the old files are backed up first. If the new build doesn't get a heartbeat through
  to the server within 90 seconds, the PC restores the old build and starts it again.
- **Version:** hover over a PC card to see the build it runs (`v1.0.0+<git commit>`).
- **One PC at a time:** with several PCs selected the server sends the command to one PC every 8
  seconds (30 PCs take about 4 minutes), because every PC downloads the whole zip (about 65 MB) from the
  server and 30 downloads at once overload its network, so only a few finished. PCs still waiting show
  "⏳ Waiting". A failed download is retried up to 3 times by the PC (this part needs the new client build).
- **Result on the card and in the log:** right after you click "Update client" each PC's card says
  "⬇ Updating" (or "⏳ Waiting" until its turn). Then you see, on the card and as a line in the event log:
  - "✔ Updated" - the PC now runs a new version (`PC #5 updated: v… -> v…`; the card text fades after 2 minutes).
  - "⚠ Same version" - the PC restarted but still reports the same version: it already had that build, or
    the update was rolled back.
  - "✖ Update failed" - nothing happened within 5 minutes (no restart, no new version). The card keeps
    this until the PC is updated again or changes version. The reason is in
    `%ProgramData%\ClubControl\client-log.txt` on that PC.
  This is judged by the server from what each PC reports, so it works with any client build, and it is
  forgotten when the server restarts.

## One-time setup per PC

> Installed with `CTime-Setup.exe`? Then the `install-server` / `install-client` steps below (firewall rules, startup entry/task) are already done - do only the Windows settings (Wake-on-LAN, Fast Startup, auto-logon) and the first-run steps.

### Admin laptop (server)

1. Copy the published server files and `install-server.ps1` into one folder.
2. Double-click `install-server.bat` (or
   `powershell -ExecutionPolicy Bypass -File install-server.ps1`). It asks for Administrator
   rights once. It:
   - Adds two Windows Firewall inbound rules (TCP 5050, UDP 5051, **Private network profile
     only**) - it never disables the firewall or changes any other rule.
   - Registers `ClubControl.Server.exe` to start automatically when you log in (the app also does
     this itself on every run, so this step is a safety net, not strictly required).
3. Start `ClubControl.Server.exe` once. The first run asks you to create the admin password.
4. CTime runs in the system tray (like Telegram Desktop) - closing the window only hides it.
   Use the tray icon's "Exit" (password-protected) to actually quit.

### Every gaming PC (client)

Each of these is a one-time setting on that PC. Steps 1-3 make Wake-on-LAN and auto-logon work;
without them "Turn on" from the admin panel, or the client starting without someone at the
keyboard, will not work.

1. **Enable Wake-on-LAN in the BIOS/UEFI.** Look for a setting like "Wake on LAN",
   "Power On by PCIE/PCI", or "Resume by LAN" under Power Management and enable it. Exact wording
   depends on the motherboard.
2. **Enable "Wake on Magic Packet" on the network adapter.** In Device Manager, open the PC's
   network adapter properties:
   - *Power Management* tab: check "Allow this device to wake the computer".
   - *Advanced* tab: set "Wake on Magic Packet" to **Enabled** (and "Wake on Pattern Match" if
     present).
3. **Turn off Fast Startup.** Control Panel > Power Options > "Choose what the power buttons do" >
   "Change settings that are currently unavailable" > uncheck **Turn on fast startup**. Fast
   Startup (hybrid shutdown) leaves the network adapter in a state that often does not respond to
   Wake-on-LAN packets after a full shutdown.
4. **Configure Windows auto-logon.** The client must be running on the logon screen's other side
   (i.e. a real desktop session) for the lock screen and timer to show, including right after a
   remote "Turn on". Use Sysinternals Autologon
   (`https://learn.microsoft.com/sysinternals/downloads/autologon`): run it, enter the Windows
   username/password for that PC, click Enable. Use a dedicated low-privilege Windows account per
   PC, not an admin account.
5. Copy the published client files and `install-client.ps1` into one folder on the PC, then
   double-click `install-client.bat` while logged in as the auto-logon account from step 4 (or, from
   a command prompt, `install-client.bat -UserId <that account>`). It asks for Administrator
   rights once and creates a Task Scheduler task that starts `ClubControl.Client.exe` at logon for
   that user, with the highest available privileges (needed for the keyboard-blocking hook and
   shutdown/restart), set to restart itself automatically if it ever exits unexpectedly, with no
   time limit on how long it can keep running. **`-UserId` matters** - if you had to use a
   temporary admin account just to run this elevated, the task still needs to target the actual
   kiosk account from step 4, not whichever account happened to run this script.
6. Log off and back on (or reboot) to confirm the client starts automatically and finds the
   server. The first time, it appears as "New PC" in the admin panel - assign it a number and
   tariff under Settings > Computers & Other.

## PCs with no LAN connection, and named resources (billiard table, PS5 room, ...)

Not everything billable runs `ClubControl.Client`: a PC with no network cable/Wi-Fi, or a
billiard table or a PS5 room, has nothing to install software on. For those, use the **"Add Computer" /
"Add Named Resource"** buttons under Settings > Computers & Other instead of waiting for
auto-discovery:

- Pick a number, pick a tariff (create one first under Settings > Tariffs if you need a new price
  tier - tariffs are freely named, not limited to a fixed pair), and Save.
- These rows never show as online/offline (there is no client to report a heartbeat), and the
  Turn-on/Restart/Shut-down buttons do nothing for them (nothing to power-cycle) - that is expected,
  not a bug. Start/Stop/Move work exactly like any other row.
- Right-click a row (or a multi-selection) for the same actions as the toolbar, scoped to just
  that row/selection.

## Manual test checklist (Phase 5 and 6)

- **Client stays running**: start the client, confirm no window ever appears (not even in the
  taskbar), and that nothing you do on that PC can close/exit it (the lock screen itself blocks
  most of that anyway, but there's no window to accidentally close now either). Open Task Manager
  (via Ctrl+Alt+Del) and end `ClubControl.Client.exe` - the scheduled task should relaunch it
  within about a minute, and it should pick up exactly where it left off (re-discover the server,
  show the correct lock/session state).
- **Wake-on-LAN**: fully shut down a configured client PC, select it in the admin panel, click
  "Turn on" (with nothing selected, it asks to confirm turning on all enabled PCs). The PC should
  power on within a few seconds. If it does not, re-check BIOS/NIC/Fast Startup settings above and
  make sure the admin laptop and the PC are on the same subnet/VLAN.
- **Shutdown / Restart**: with a client online, select it (or several, or none for "all"), click
  "Shut down" or "Restart". If any target has an active session you are asked to confirm first.
- **Reports**: open Reports, switch between the Computers/Other buttons, try Shift, Day, Week,
  Month and Filter (from / to, with times) after running a few test sessions (prepay, postpay) on
  both kinds. Check totals and the per-PC/per-tariff/per-type breakdowns match what you started,
  and that an "Other" session never shows up in the Computers report or vice versa.
- **Manual resources**: click "Add Computer" and "Add Named Resource" (it asks for a name, e.g. "Table 3"), confirm both appear in the main
  panel with the right icon, can Start/Stop/Move a session, and never go "offline" or
  respond to Turn on/Restart/Shut down.
- **Tariffs**: Settings > Tariffs - add a new tariff, rename an existing one, save, and confirm
  the new/renamed name shows up immediately in the Add dialogs and on the cards.
- **Daily backup**: check `%ProgramData%\ClubControl\Backups` - a `club_YYYY-MM-DD.db` file should
  appear within an hour of the server running on a new day. Older backups beyond the newest 30 are
  deleted automatically.
- **Damaged database**: every time the server starts it checks `club.db` before using it. If the file is
  damaged (a power cut, a failing disk, a virus), it says so and offers to restore the newest backup that
  passes the same check (Yes) or to exit (No). The damaged file is never deleted: it is kept next to the
  database as `club_damaged_<date>_<time>.db`. Anything entered after that backup is lost. If there is no
  good backup it changes nothing and tells you to copy `C:\ProgramData\ClubControl` somewhere safe.
- **Unexpected errors**: an error in the admin panel no longer closes the server (the gaming PCs depend on
  it). It is written to `%ProgramData%\ClubControl\server-log.txt` (the same error at most once a minute;
  the file is rotated at 2 MB) and the tray icon shows a short notice, at most once every 10 minutes. An
  error while the server is still starting up, or on a background thread, still ends it, with a message.
  If you see the notice often, send me `server-log.txt`.
- **Languages**: Settings > General > "Admin panel language" (Russian/Uzbek) and "Lock-screen
  language" (Uzbek/Russian/English). The lock screen/timer on the client update immediately; the
  admin panel asks you to restart CTime to fully switch (already-open windows keep their
  text until then).
- **Theme**: Settings > General > "Theme" (Light/Dark) - should apply immediately on Save, no
  restart needed, including the cards and the window title bars.
- **Auto-shutdown**: Settings > General > "Shut down idle locked PCs after" (minutes, 0 =
  disabled; default 1 on a fresh install). Lock a PC (end its session, or just leave a configured
  PC unstarted) and wait - it should shut itself down on its own once the timer elapses. It must
  **not** shut down while "Limit reached" (waiting for payment) or mid-session. If you're
  upgrading an existing installation rather than starting fresh, this is **disabled (0)** by
  default on your existing settings row - set it explicitly in Settings if you want it.
- **Items**: start a session, select its card and click "Add item" (or right-click > Add item), enter
  a name and a price, repeat for a second item and Close. Hover the card to see the items total, then
  Stop: the payment window (postpay) lists the time charge, each item and the total; for prepay the
  stop window shows "Items to collect now". Reports show an "Items sold" box.
- **Bulk start**: select several PCs (or named resources) that share one tariff (Ctrl/Shift-click or
  drag), click Start - one dialog should start identical sessions on all
  of them. Try mixing PCs with different tariffs selected together - it should refuse with a clear
  message instead of guessing. Try it with one of the selected PCs already mid-session - it should
  start the rest and tell you which one it skipped.
- **Right-click menu**: right-click a card for the action menu; right-click empty space
  and confirm nothing pops up.
- **Firewall rule on first run**: on a fresh admin laptop (rules not yet added), run
  `ClubControl.Server.exe` as Administrator once, or run `install-server.ps1` - check
  `netsh advfirewall firewall show rule name="ClubControl Server (TCP 5050)"` reports the rule.
- **PC auth token provisioning**: assign a brand-new "New PC" a number and tariff and Save; check
  `%ProgramData%\ClubControl\client-token.dat` appears on that PC within a few seconds (its next
  heartbeat). Restart the client - it should reconnect normally. Then manually delete/corrupt that
  file and restart the client again - the server's event log should show a rejected-heartbeat
  entry and the PC should show offline/stuck (not silently keep working), until you clear and
  reassign its Number in Settings to re-provision it.

## Database upgrades

The server now uses real EF Core migrations (`src/ClubControl.Server/Data/Migrations`). On every
start it applies any migration it hasn't applied yet - **your data survives future updates**;
you never need to delete `club.db` again after this point.

Before it applies a migration to a database that already has data, the server saves a full copy as
`%ProgramData%\ClubControl\Backups\club_before-upgrade_<date>_<time>.db` (kept until you delete it).
If an upgrade ever fails, the server shows the reason and does not start; restore that copy to go back.

**One-time exception:** if your `club.db` was created before this change (anything up through the
Phase 6 build that still used `EnsureCreatedAsync`), delete it once more
(`%ProgramData%\ClubControl\club.db`) before running this build - after that, upgrades are safe.

When a future change needs a schema update, it is done via the "Add EF Migration" GitHub Actions
workflow (Actions tab → run it with a migration name) rather than by hand, since generating a
migration requires actually building the WPF project.

## Security notes

- **Network traffic is plain HTTP, not TLS.** Kestrel listens on `http://0.0.0.0:5050`; SignalR
  traffic (including the one-time delivery of a PC's auth token - see below) is unencrypted on
  the LAN. This is an accepted trade-off for a single-club, physically-controlled private
  network with no existing certificate infrastructure to distribute to ~30 client PCs - adding
  real TLS would mean generating a certificate and getting every client to trust it, which is a
  deployment project of its own. If the club's network is ever not fully trusted (e.g. a shared
  building network, guest Wi-Fi on the same VLAN, anything beyond PCs you physically control),
  put the server behind a LAN-only reverse proxy/VPN or revisit this before relying on it.
- **Sending games.** The order to copy or install is signed for each PC with its secret token, and so is the list of files with their
  SHA-256 checksums; a file that does not match is not used. A PC only listens on port 5052 while it has a game to send, and only answers the PC the server
  named. The files themselves are not encrypted on the LAN. Shortcuts are accepted only if they start something inside that game's folder. The Visual C++
  and DirectX installers must match the checksums built into CTime or carry a valid Microsoft signature.
- **Per-PC identity.** A gaming PC's `MachineGuid` alone is no longer enough to speak for it.
  The first time a PC heartbeats *after* you give it a number and tariff (Settings > Computers &
  Other), the server mints a random secret token for it, sends it once, and the client stores
  it locally (`%ProgramData%\ClubControl\client-token.dat`). Every heartbeat after that must
  include the matching token, or the server ignores it outright (logged as a rejected-heartbeat
  event) - so a second machine that merely learns or guesses a real PC's GUID can no longer take
  over its commands or overwrite its reported IP/MAC/hostname. A brand new, not-yet-configured PC
  is still trusted at face value the moment it first appears as "New PC" (same as before) - that
  bootstrap moment is unavoidable without a separate out-of-band provisioning step, and is no
  weaker than today's "recognise it by hostname/IP in the list" process.
- **Revoking/rotating a PC's token:** clear its **Number** in Settings > Computers & Other and
  Save. That wipes its stored token; the next heartbeat (from whatever machine next claims that
  GUID) re-provisions a fresh one the moment you reassign a number. Use this if a PC is replaced,
  reimaged, or you suspect its token leaked.
- **Admin panel:** the SignalR hub (`ClubHub`) exposes only `Heartbeat`, `ReportManualUnlock` and `ReportRepairEnded`
  (Ctrl+Shift+F12 was used) to connected PCs - no session/billing/command RPCs are reachable from a terminal. The admin panel calls
  `SessionService` in-process, in the server's own process, never over the wire.
- **SignalR detailed errors** are only enabled when `ASPNETCORE_ENVIRONMENT=Development`; a
  normal install (no such variable set) never sends exception details/stack traces to clients.
  Unhandled hub exceptions are still captured server-side via ASP.NET Core's default logging.

## Notes and known limitations

- Reports' "income" reflects each session's stored amount - a postpay session still running
  during the report period contributes 0 until it ends, same as everywhere else in the app.
- A handful of internal validation error messages (e.g. "Payment must be between X and Y UZS")
  are still English-only; all screen labels, buttons, and the lock screen are translated.
