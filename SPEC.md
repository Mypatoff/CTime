# CTime — Specification

Computer club PC lock and billing system for Windows 11, inspired by GameClass 3 but much simpler.
One club, one admin laptop (server), up to ~30 gaming PCs (clients) on the same local network.

## 1. Architecture

- **ClubControl.Shared** (net8.0): DTOs, enums, SignalR message contracts, constants (ports).
- **ClubControl.Server** (net8.0-windows, WPF): ONE app that is both the server and the admin panel.
  - Hosts ASP.NET Core (Kestrel) in-process with a SignalR hub on `0.0.0.0:5050`.
  - Listens for UDP discovery on port `5051`.
  - SQLite database (EF Core) in `%ProgramData%\ClubControl\club.db`.
  - Runs in the system tray like Telegram Desktop: closing the window only hides it; tray menu has "Open panel" and "Exit"; Exit requires the admin password.
  - Starts automatically with Windows (registry Run key). Single instance only.
- **ClubControl.Client** (net8.0-windows, WPF): runs on every gaming PC. Lock screen + session timer + command executor.
  - Started at user logon by a Task Scheduler task with highest privileges (created by an install script).
  - Windows auto-logon is configured manually on each PC (document it in README, e.g. Sysinternals Autologon).
- **ClubControl.Tests** (xUnit): billing and session-rule tests.

## 2. Networking

- Client finds the server by UDP broadcast on port 5051; the server answers with its IP, port and a server ID. The client remembers the server ID and ignores other servers.
- Client keeps a SignalR connection to the server, auto-reconnects forever, sends a heartbeat every 5 s.
- Server marks a client Offline if no heartbeat for 15 s.
- Client identity: Windows MachineGuid (`HKLM\SOFTWARE\Microsoft\Cryptography\MachineGuid`). The client also reports its IP, MAC address and hostname.
- A new, unknown client appears in the admin panel as "New PC" until the admin gives it a number and class. The client installer asks for a short PC name ("no23", `ClientName`, saved in `%ProgramData%\ClubControl\client-name.txt`); the client reports it as its hostname (else the Windows computer name) and the card of a PC without a number shows it instead of "–". Settings > Computers shows it in the read-only "PC name" column.
- **Windows reinstalled on a PC:** the client gets a new machine id and shows up as a second "New PC". In Settings > Computers give it the old PC's number: if that PC is not connected, the server asks "same computer after a reinstall?" and, on Yes, the old row (number, tariff, sessions, reports) takes over the new machine id and the empty "New PC" row is removed (`PcRetirement.TakeOverAsync`). The next Save gives the new client a fresh auth token.
- **Delete (Settings > Computers):** a PC/resource that never had a session is removed. One with session history is kept so reports still show it, but renamed "*Old PC 6" (`Pc.RetiredPrefix`), without number, machine id and token, disabled and hidden from the Settings grid and the main panel; its number can be used again. Refused while a session is running on it (`PcRetirement.RemoveAsync`). No schema change.
- Once a PC has a number and class, the server mints it a random secret token on its next heartbeat and sends it once; the client stores it and must present it on every later heartbeat, or the server ignores that heartbeat entirely (no state change, no commands). This stops a second machine from taking over a PC's identity merely by knowing or guessing its MachineGuid. Clearing a PC's number (Settings) revokes its token; reassigning a number re-provisions a fresh one. See README.md "Security notes" for the full rationale and the accepted plain-HTTP (no TLS) trade-off.
- First run of the server (elevated) adds Windows Firewall inbound rules for TCP 5050 and UDP 5051, Private profile only. The firewall is never disabled.
- A gaming PC that sends games to others adds one rule for TCP 5052, local network only (section 7e).

## 3. Time

- The server's clock is the only source of truth. The client never uses its own system clock for session time.
- The server sends remaining/elapsed seconds; the client counts locally with a monotonic timer (Stopwatch) and re-syncs on every heartbeat.

## 4. Client behaviour

**States:** Locked, Prepay session, Postpay session, Limit reached (locked), Manually unlocked.

**Lock screen (Locked / Limit reached):**
- Borderless fullscreen topmost window on every monitor; re-asserts topmost every 2 s.
- Shows club name, clock, class, custom text (never a price) and, as the largest thing on the screen, the PC number. "Limit reached" shows "Please go to the admin".
- **Look** (shared with the game screen, `ClubControl.Client/Look`): a dark wall lit by a light strip. Blue = free, orange = limit reached. Drawn for a screen 1080 units high and scaled as a whole (`PlayerScreen`). Font: Tektur, built into the program (`assets/fonts`, SIL Open Font License).
- While locked, a low-level keyboard hook (WH_KEYBOARD_LL) blocks: Win keys, Alt+Tab, Alt+Esc, Ctrl+Esc, Alt+F4. Hook is removed when unlocked. The lock windows have no window menu (Alt+Space), refuse to close, and are fitted again when the monitors or their resolution change.
- Do NOT change Windows policies, registry shell, or Task Manager settings (one exception for the shell: the game screen, section 7d). Ctrl+Alt+Del cannot be blocked and that is accepted.

**Session timer (unlocked):**
- Small always-on-top movable window in a corner.
- Prepay: counts down remaining time. Postpay: counts up elapsed time (the cost is never shown to the client).
- No "Finish" button. Only the admin can end a session.
- Warnings (popup + sound) at configurable minutes left, default 5 and 1 (prepay only).
- Postpay: warning when cost reaches 90% of the tariff maximum.

**Staff unlock (replaces the old automatic offline unlock):**
- A PC never unlocks itself because the server is unreachable. Instead, on a locked PC (Locked / Limit reached) staff press **Ctrl+Shift+F12**; a password window opens and the correct password unlocks the PC. This works whether or not the server is reachable, because the PC may lock itself for no good reason.
- The password is a separate "PC unlock password" in Settings (General). Only its PBKDF2 hash is sent to the clients (with ApplySettings, on connect and on every Settings save) and cached on disk, so the hotkey works after a reboot with the server down. Wrong guesses are throttled like the admin login (5 tries, then 30 s, doubling).
- After unlocking the PC is in free use (no session, no billing) with a small "Repair" label, until staff press **Ctrl+Shift+F12 again** or the server sends a command that changes its state (Lock, Unlock, a session). Pressing it again locks the PC at once, without a password, back to the lock screen it was opened from (Locked or Limit reached), with or without a server; holding the keys counts as one press (`HotkeyRepeatFilter`). If the PC is connected the server logs a "manual unlock" event; if not, it is reported when the connection returns.
- **Repair (admin panel):** when a PC with no session is unlocked this way, its card changes from Locked to **Repair** (purple, 0 UZS) and a "Repair" counter appears in the top bar. It ends when staff close it on the PC with Ctrl+Shift+F12 (the PC reports `ReportRepairEnded`, which can only turn Repair into Locked, and the event log gets a line), when a session is started on it, or when the PC reconnects and is locked again (reboot, or offline for more than 15 s). A PC that is locked at its cost limit keeps showing its session instead (the unlock is only logged).
- **During a session** the same keys work only on PCs with the game screen (section 7d); on a normal PC the player already has all of Windows. After the password staff get the Windows desktop, and the session is not touched: same timer, same price, the time goes on, and the card on the server keeps showing the session. Only the event log gets a line when the repair is opened and closed. Windows watches for the keys here (`SessionHotkey`, RegisterHotKey), not the keyboard hook, so the game's key presses do not pass through the client.
- **Sessions while the server is unreachable:** the PC keeps running the session on its own clock. Prepay counts down and, at 00:00, the PC ends the session exactly as the server would (after-session action, then lock). Postpay keeps growing the cost with the same billing math as the server (`BillingCalculator.PostpayCostWithOpenSegment`) and, at the tariff maximum, locks as "Limit reached". While the server is reachable none of this locking happens on the client - the server stays the only one that ends sessions.
- When the server comes back to a PC it considered offline, it sends the PC's current state (so a manually unlocked PC is locked again, or continues its session). No warning message.

**Commands from server:** Lock, Unlock, StartSession, UpdateSession, EndSession, Shutdown, Restart, ApplySettings.

**Questions from server (the PC answers):** its running processes, and "end this process" (section 7c).

**After session ends:** depending on settings, either (a) close processes whose names are in a configurable list (e.g. steam.exe, game exes), or (b) restart the PC. Then lock.

## 5. Sessions and billing (server-side logic, unit-tested)

- Every price is in UZS. Round every charge UP to the nearest 100 UZS.
- **Charge per started minute.** A charge is never below the tariff minimum.
- **Prepay:**
  - Start by money: minutes = floor(money / pricePerHour × 60).
  - Start by time: price = minutes × pricePerHour / 60 (rounded up to 100).
  - Payment must be between tariff min and max; total paid in one session cannot exceed max.
  - Ends automatically when time runs out. Early stop: only the time used counts as income; the unused money (shown in the stop window) is handed back, and the session is recorded at the money used. If it runs out by itself, nobody collected the money for items on its bill: unpaid bar items stay in the Unpaid list, items typed in by hand get a Warning line in the event log.
- **Postpay:**
  - Open session, counts up. Current cost = started minutes × price/60, never below min.
  - When cost reaches the tariff maximum → client goes to "Limit reached" (locked), session waits for the admin.
  - Admin ends it → payment window shows amount due → admin clicks "Paid" → session closed, PC locked.
- **Items:** during a running session the admin can add things the client bought (name + price) from the Add item button / right-click menu; they are listed with the time charge and added to the total in the stop and payment windows. Items never change the time charge, the prepaid time or the tariff limits, follow the session if it is moved, and are totalled separately in Reports (Items sold).
- **Note:** the start dialog has an optional note (e.g. "birthday group"); it is saved with the session and shown in the card tooltip and the event log. There is no free-time option any more (older free sessions still show in reports).
- **Move:** select two cards of the same kind and tariff and press Move: a running session moves onto a free card, or two running sessions swap. A session is stored as segments (PC, price per hour, start, end).
  - Prepay: the remaining time is unchanged (same tariff, so the price is the same).
  - Postpay: the cost so far is kept; counting continues at the same price.
- **Power cuts / restarts:** every session and every PC state is saved to the database immediately. On server start, active sessions are restored. A prepay session whose end time passed while the server was down is closed at its planned end time. Postpay keeps counting (customer was playing).

## 6. Power control

- **Turn on:** Wake-on-LAN magic packet (UDP broadcast) to the MAC reported by the client.
- **Shut down / Restart:** command to the client.
- Each works on one PC, selected PCs, or all PCs. Ask for confirmation if any target PC has an active session.
- README must explain the one-time PC setup: WoL in BIOS, "Wake on Magic Packet" on the network adapter, Fast Startup OFF.

## 7. Admin panel (Server app UI)

- On open: login prompt. First run asks to create the admin password (stored hashed, PBKDF2). Until a staff account exists it asks only for the admin password; after that it asks for a login and a password (admin or staff, section 7b).
- Password reset: if a file named `reset-password` exists next to the exe at startup, allow setting a new password, then delete the file.
- **Main window = one screen, GameClass style:**
  - Toolbar: only what is used every day: Start, Stop, Move, Add item, Sell | Turn on, Restart, Shut down (each with "selected / all") | Open/Close shift, Settings, Reports, Log out. Things needed now and then (Update server, Update client, Send games, Install Visual C++ and DirectX) are in Settings > Maintenance; Update client and Send games are also in the right-click menu.
  - Table, one row per PC, multi-select. Columns: connection dot (green online / grey offline), PC number, class, state, session type, amount (paid or current cost), start, end, remaining.
  - Card colours: offline (switched off / not connected) = red, connected and free = blue, session running (prepay or postpay) = green, limit reached = orange. Offline overrides the others; nothing is greyed out.
  - Event log panel at the bottom; drag the bar above it to resize it, down to the edge to hide it, double-click the bar to hide / show (the height is remembered in `%ProgramData%\ClubControl\log-panel-height.txt`). It lists (PC connected/disconnected, session started/ended/extended/moved, warnings, limit reached, manual unlock, power commands). Events are also saved in the database.
- Separate windows: Start session, Move, Postpay payment, Settings, Reports.
- **Two pages:** the title row has a "Computers | Bar" switch. Computers is everything above; Bar is section 7a. The orange **Unpaid** chip in the title row (both pages) shows how many bar sales are waiting for payment and the amount; clicking it opens the list.

## 7a. Bar (shop)

A small shop for drinks and snacks, in the same `club.db` (a port of the useful parts of the old ShopKeeper program; its billiard page is not ported, "Other" resources cover that). Logic in `BarService`, tests in `BarServiceTests`.

- **Products:** name and price (UZS). Archived instead of deleted, so history keeps pointing at them. **Stock is not counted**: selling never checks or changes how many are left, and there is no "Adjust stock" or stock log. (The old `BarProduct.Stock` column and `BarStockMovements` table stay in the database unused, so no migration was needed; old stock-log rows are still removed by the monthly cleanup.)
- **Selling:** search, the list shows the **best sellers first** (units sold, cancelled sales not counted; ties and unsold products A-Z). Quantity, optional **cups (stakan)** at the cup price set on the Products tab (the price is copied into the sale), and **Sell to**: the counter, or a PC / resource with a running session. A sale is checked and saved in one transaction (stock, sale, stock log, event log).
- **Sell to a PC:** it is always also a bar sale (shown in sales and reports). Paid (the client already paid), it is only a bar sale and the session's bill is **not** touched. Unpaid, it is added to that session's bill as an item (`SessionExtra`, shown in red in the Add item, Stop and Payment windows) and the client pays it when the session is stopped; removing the item from the session cancels the bar sale. In the Add item window the "From the bar" tab does this; "Something else" is the old free-text item.
- **Unpaid:** tick **Unpaid** and write a **comment** (who owes it; required), at the counter or for a PC. An unpaid sale to a PC **is** on the session's bill; stopping the session (the admin collects the bill) marks it paid. Until then it is in the unpaid list (the title-row chip); **Mark paid** there while the session still runs takes it off the bill (so it is never paid twice). It counts as income the day it is paid. It can also be cancelled.
- **Cancelling a sale** just marks it cancelled. A sale on a PC's bill can only be cancelled while that session is running.
- **Shifts:** a bar sale belongs to the working shift (smena) that is open when it is made (`BarSale.ShiftId`); with none open, the sale opens one, like a session does. Selling at the bar and being paid a debt count as activity, so the idle auto-close (8 h) does not close a bar-only shift that is in use.
- **Reports:** the Bar tab is **per shift, not per day**, and does not follow the Day / Week / Month buttons. It lists every shift opened in the last 30 days (and the open one), newest first: counter sales, sales paid at a PC, debts paid in that shift (a debt is income of the shift it is paid in, `BarSale.PaidShiftId`), what was handed out on credit, total income, units. Selecting a shift lists its products. The unpaid total (all shifts) is shown above the list. Also in the CSV.
- **History is kept for one month** (`BarCleanupService`): once a day (first run 5 minutes after the server starts, so the day's backup exists) bar sales older than 30 days are deleted together with any stock-log lines left over from older versions. Never deleted: a sale that is still owed, and a debt paid or a sale cancelled within the last 30 days (that is when its money counts). A line in the event log says what was removed. The daily backups (30 kept) still hold the older data.
- **Import:** Products tab, "Import old shop database": reads a ShopKeeper v1.3 `shop.db` (schema version 5, read-only) and copies products, sales and the cup price (stock levels and the old stock log are not imported) into an empty bar. Makes a copy of `club.db` first (`club_before-bar-import_*.db`), runs in one transaction, and refuses a second import.

## 7b. Admin and staff

One admin and at most one shared staff account. Rules in `StaffAccount` (Shared), tests in `StaffAccountTests`.

- **Setting it up:** Settings > Staff (only the admin can open Settings) holds the staff login and password (`Setting.StaffLogin`, `Setting.StaffPasswordHash`, PBKDF2; migration `AddStaffAccount`). An empty login means no staff account. An empty password box keeps the current password. The login `admin` is reserved, and a login is at most 32 characters.
- **Logging in:** once a staff account exists, the login window also asks for a login: `admin` with the admin password, or the staff login with the staff password. Logins ignore upper/lower case and spaces around them; passwords do not. Both share the login lockout (5 tries, then 30 s, doubling). Without a staff account the window asks only for the admin password, as before. Every login writes a `LoggedIn` line to the event log.
- **Log out:** the "Log out (Admin / Staff)" button at the right end of the action bar hides the panel and shows the login window for the next user. The server keeps serving the PCs the whole time. Cancel leaves the panel in the tray, and "Open panel" then asks for a login first. The event log is emptied only when the server starts, not at a Log out.
- **Staff can:** Start, Stop, Move, Add item (and remove items), Sell, the Bar page (selling, cancelling sales, Unpaid: mark paid / cancel), Turn on / Restart / Shut down, Processes (section 7c), Open / Close shift, and Reports for the current shift.
- **Admin only:** Settings, Update server, Update client, Send games, Install Visual C++ and DirectX (section 7e), the Bar's Products tab (products, prices, cup price, import of the old shop), Reports for days / weeks / months and older shifts, and tray Exit (admin password, as before). The buttons are hidden for staff (`MainWindow.ApplyRole`, `BarView.ApplyRole`).
- **Reports for staff:** only the newest shift (the open one, or the one just closed, to hand over its cash). There are no Day / Week / Month buttons and no arrows, the Bar tab lists only that shift, and the CSV export has only that shift.

## 7c. Processes on a PC

Right-click a connected computer > **Processes**: a window like Task Manager for that PC (`ProcessesWindow`), for both admin and staff.

- **List:** the PC answers with its running processes (`RunningProcesses.List` on the client): name, main window title, memory, process id. By default only apps (a visible window on the player's desktop) are listed, biggest first. "Show background processes" lists all (`ProcessListView`). Refresh asks again.
- **End process:** ends the selected process after a Yes/No question (`RunningProcesses.End`, `Process.Kill`). The PC refuses Windows-critical processes and CTime itself (the `ProcessNameList.ProtectedProcessNames` list, which includes explorer); those rows are grey and the button is off. The id must still belong to a process of the same name, because Windows reuses process ids. The answer is Ended, NotRunning, Protected or Failed (Windows refused, or it did not close within 5 s). An ended process writes a `ProcessEnded` line to the event log.
- **How:** SignalR client results. The server asks (`RemoteProcessService`, `IHubContext.Clients.Client(id).InvokeCoreAsync`) and waits at most 10 s for the PC's answer. The PCs cannot call anything new, so the hub exposes only `Heartbeat`, `ReportManualUnlock` and `ReportRepairEnded` to them. The server's SignalR message limit is 512 KB (the default 32 KB is smaller than a full process list, and an over-limit answer would close the PC's connection).
- **Errors** are shown in the window: PC not connected, PC did not answer in 10 s, or a client from before this feature, which answers "Client didn't provide a result" (then use Update client on that PC).

## 7d. Game screen (instead of the Windows desktop)
For PCs where the admin ticks "Game screen" (Settings > Computers, `Pc.GameScreen`): players see only the games staff chose, not the Windows desktop, and cannot open Windows settings, a browser or a downloaded program.
- **Program:** `ClubControl.Shell.exe`, installed in the client's folder. Windows starts it at logon instead of explorer.exe, because the client sets the `Shell` value of that Windows account (HKCU only; never HKLM, never policies). It runs with the player's normal rights, so games do too. It shows the games and a bar with the open windows, volume, mouse speed and acceleration, keyboard language and clock. It also starts the logon programs explorer would start (Run keys, Startup folders; not RunOnce, not what is switched off in Task Manager).
- **Look:** the games stand on the light strip of a dark room. The game the mouse is on is selected, without a click: its name fills the screen, its icon grows, and the light takes the main colour of that icon (`IconPixels.Light`; a grey icon gives white light). The last one stays selected when the mouse leaves. On the way up to the Play button the mouse has to stay on a game for a moment, so that crossing others does not change it (`GameHover`), and while a game is starting only a click selects another. The Play button or a double-click starts the game; until it is there the button says "Starting..." and a light runs along the strip. More games than fit on one shelf get more shelves, then smaller icons (`GameShelves`). Icons with only 48 pixels or less stay small on a coloured plate instead of being blurred. The PC number at the top comes from the client (`GameScreenConfig.PcNumber`); the time at the top right is the client's timer window, which is large only while the game screen is in front. Nothing moves while a game covers the screen.
- **Win+D** (`WinDKey`): without explorer.exe the key would do nothing, so the game screen takes it. It minimises every open window, so the games and the bar show; the programs keep running. Pressed again, it brings them back (as do the bar's buttons). Nothing on the lock screen. The key is given back before the repair desktop starts.
- **Which games:** until staff save a choice in "Choose games", the game screen follows the desktop: every shortcut there to an installed program, and Steam links (`GameScanner.OnDesktop`). Left out: browsers, Windows' own programs, web links, and anything stored in Downloads, Documents, on the desktop or on a USB stick (`ProgramRules.CanShowByItself`), so a player cannot turn a download into a game. The list is made again when the client connects or the settings are saved, and when a repair is closed. After staff save, only their choice counts; saving with nothing ticked goes back to the desktop. A game is started in the "Start in" folder of its shortcut, or in the folder of its program when that is empty or gone (`GameEntries.StartFolder`).
- **Games started by a script** (`.bat`, `.cmd`; `ScriptFile`) follow the same rules as an .exe. The script runs without its black window, because Windows 11 may show that in Windows Terminal, where a player could open a command line. So a script that asks something (a menu, "press any key") cannot be answered. Command windows that can be seen are still closed. Scripts in the Startup folder are not started.
- **On / off:** the client writes or removes the `Shell` value at once and restarts the PC when it has been locked and idle for 30 s (or it takes effect at the next normal start). At most one such restart per 10 minutes. All decisions are in `GameScreenPlan`.
- **Blocking** (`ProgramRules`, `ProgramBlocker`, once a second, only on these PCs, off in Repair): browsers, Settings, Control Panel, Task Manager, regedit, management consoles, script hosts and folder windows are closed; cmd / PowerShell / msiexec / rundll32 only when they have a window (games install things with hidden ones). Any program in Downloads, on the desktop, in Documents or on a USB stick is ended, except the chosen games. More names: Settings > General (`Setting.BlockedProgramsCsv`).
- **Web window** (`WebWindow`, rules in `WebWindowRules` and `WebVisit`): launchers log in through a browser (FACEIT, Epic, Riot, Discord...). When a program starts a blocked browser with a web page, the client closes the browser and passes the address on (`WebWindowPipe`), and the game screen shows that page in its own window: Microsoft's WebView2 (a part of Windows 11) without address bar, tabs, downloads, file dialogs, printing, context menu and browser keys.
  - **What opens:** any page a program asks for, except search engines and portals (Google, Bing, Yandex...; their logins do open), addresses that are a number or have no dot (the router, other PCs of the club) and Windows' own links. `http` becomes `https`.
  - **Where it can go from there:** the site of that page (with other sites of the same company, a short list), the usual logins ("Continue with" Google, Steam, Apple, Microsoft, Facebook, Discord, VK...; of big sites only the login pages), and where the program's page passes on to by itself, until the player clicks something. A link to any other site is refused with a notice.
  - **Back to the program:** pages that a program on this PC serves (`http://127.0.0.1`), and links that belong to an installed program (`ProgramLinks`), never to a part of Windows or a browser; of Steam only those that start a game or join a server. A page may open a second window ("Sign in through Steam"), with the same rules.
  - **Never over a game:** while a full-screen program is in front the window opens minimised on the bar.
  - Private mode: closing the window forgets the login, and it closes by itself when the PC locks. It runs as a second process of `ClubControl.Shell.exe` (`--web-window`), so a page that hangs does not touch the game screen. A desktop shortcut to a faceit.com page (.url) counts as a game and opens in it; shortcuts to other web pages do not. No setting: it works on every PC with the game screen. The game screen's log has a line for every page that was opened or refused, only its host.
- **Repair:** Ctrl+Shift+F12 + password opens the real Windows desktop with nothing blocked, and the "Choose games" window. It works on the lock screen and during a session. The hotkey again asks "Close repair?" and brings the game screen back **without a restart** (`GameScreen.ReturnAsync`): programs with a window that were started during the repair are ended, explorer.exe is asked to close itself (Windows' Restart Manager, after 10 s the "Exit Explorer" message; it is never killed), and the game screen starts. The player's games stay open. If the desktop does not close, the PC restarts - at once when it is locked, after a question when a session is running (the session goes on over the restart, the games do not). Another session that starts during the repair waits behind the lock screen for the few seconds this takes (`GameScreenPlan.ClosesDesktopBefore`). After a network failure during a repair the PC is locked and restarts only after 15 minutes.
- **Mouse:** a player's mouse settings last until the PC locks; then the ones saved in Windows come back.
- **If it fails:** the client starts the program again when it has been gone for 10 s; after 3 times in 3 minutes, or 2 restarts without it appearing, it gives up: normal desktop, blocking stays on, a line in client-log.txt. It tries again with the next client version or when the tick is turned off and on.
- **Uninstall** runs `remove-game-screen.ps1` (removes the value for every account on the PC) before files are deleted.
- **Limits:** Steam's own browser works (Steam needs it). A renamed browser in another folder is not recognised. A link in a chat (Discord) opens in the web window too, but only that one site. A login through a site that is not on the list is refused until it is added. On an administrator account this keeps players out, not a determined attacker.

## 7e. Sending games to other PCs
Admin only. One job at a time, kept in memory (`GameJobService`): closing the server ends it, and sending again continues where it was. No database table.
- **What is sent:** folders in `C:\Games`, `C:\Program Files` and `C:\Program Files (x86)` of one PC (each folder = one game; `GameRoots`) and the desktop shortcuts that start something in them. Not the registry, not saved games in Documents. A game arrives in the same one of the three folders. In Program Files, Windows', Microsoft's (but not "Microsoft Games") and drivers' folders and CTime itself are neither listed nor accepted. Nothing is deleted on the other PCs; a file that differs is replaced.
- **How:** the server asks and the PCs answer (SignalR client results, no new method that a PC can call). The files go directly between the PCs over TCP 5052 (`GameSender` / `GameReceiver`, own small protocol `GameWire`). A PC that has a game sends it on to others (`GameSendPlan`), so the number of senders doubles.
- **A game that changes on the first PC meanwhile** is listed and scanned again, and PCs that already had the older version get the difference.
- **Only locked PCs work** (`GameWorker.SetAllowed`). A session, an update or a repair pauses the work; it goes on afterwards. Restarts for the game screen and auto-shutdown wait until the work is done (not when only PCs that are off still need something), and the program blocker does not end the installers.
- **Safe copy:** files arrive in `.ctime-incoming` inside the game's own one of the three folders (from `C:\Games` they would keep rights that let players change them) and are moved into place when the whole game is there and every SHA-256 is right. Before the first file is moved, all files to be replaced are tried: one in use means nothing is changed (`CannotWrite`). Links (junctions) anywhere between the games folder and a file are refused for reading, writing and deleting (`GameFolder.RefuseLinks`), because the client has administrator rights. A broken copy continues later; leftovers go after 3 days. 5 GB stay free. The received files are tried as well (the antivirus may have taken one away), and until the first move a player who comes stops it. A game with a link to another disk in it is not sent: it would arrive incomplete.
- **Security:** orders and offers are signed with the PC's own token (`GameWorkSigning`); the signed checksum covers the list of files, and the list covers every file. A sender listens only while it has an offer, answers only the PC it was told, and gives out only files on the list. Names and paths are checked on both sides; a shortcut is accepted only if it starts something in that game's folder.
- **Viruses:** the first PC scans each game with Windows Defender before it is sent (`-DisableRemediation`: nothing is deleted there). A finding stops that game until the admin decides; the other games go on. "Send anyway" is only for the threats that were shown: a new one is asked about again. "Not checked" is shown too.
- **Firewall:** the sending PC adds "CTime games (TCP 5052)": this program, this port, local subnet only, all network profiles (the network of gaming PCs is often set to "public"). Removed by the uninstaller.
- **Visual C++ and DirectX** (`GameHelpers`): 13 Microsoft packages. The server downloads them once to `%ProgramData%\ClubControl\GameHelpers` and checks each against the built-in checksum, or, if Microsoft changed the file, its signature (`GameHelperFiles`). Each PC looks what is missing, downloads that from the server, checks it again and installs it silently, four PCs at a time. The installers run from the client's own folder, which players cannot change, not from Temp. A setup that fails is tried again up to 3 times, because Windows installs only one thing at a time. The client must run as administrator.
- **Errors** are shown per PC: no space, a file in use, no connection (firewall), old client, not an administrator. The event log gets one line per PC and one at the end.

## 8. Settings

- **Computers:** number, class (Standard / VIP), enabled switch (disabled PCs stay locked and are hidden from "all"), IP/MAC/hostname shown read-only.
- **Tariffs:** one per class: price per hour, minimum payment, maximum payment.
- **General:** club name, lock-screen text, lock-screen language (Uzbek / Russian / English), admin panel language (Russian / Uzbek), warning minutes, after-session action (close process list / restart), process list, PC unlock password, change admin password (current + new + confirm; empty = unchanged).
- **Staff:** the staff login and password (section 7b).
- **Maintenance:** buttons that work at once, without Save: Send games, Install Visual C++ and DirectX, Update client, Update server.
- **Update notice:** the server asks GitHub once a day for the newest released version (a `vX.Y.Z` release, not the build of every push). If it is higher than its own, the admin sees an "Update available" chip on the main panel; clicking it opens Update server. No popup, nothing shown without internet, never installed by itself, never offers an older version. "Update anyway" only reinstalls exactly the same build (the release text says its commit).

## 9. Reports

- A row of buttons `←  Day | Week | Month  →`: Day is today, Week is the last 7 days, Month is the 1st of this month up to today. The arrows step one day back / forward and only work in Day mode (greyed out otherwise). No date pickers.
- Total income, number of sessions, total hours.
- Sessions list (first tab, newest first): one row per session with the PC / other resource, start, end ("running" if not ended), duration, type, tariff, amount, items and note. Also in the CSV export.
- Breakdown per PC, per class (Standard / VIP), per session type (prepay / postpay).
- The Reports window opens from the toolbar button (top right, next to Settings) or the right-click menu on the main panel.
- Staff see only the current shift (section 7b).
- The stop window (prepay) and the payment window (postpay) show, for each PC, when the session started and how long it has run.

## 10. Reliability

- Automatic daily backup of the database to `%ProgramData%\ClubControl\Backups`, keep last 30.
- At startup `club.db` is checked (`PRAGMA integrity_check`) before it is used; if it is damaged the admin may restore the newest good backup, and the damaged file is kept (`club_damaged_*.db`), never deleted.
- An unexpected error in the admin panel after startup is logged to `server-log.txt` and shown as a tray notice; it does not close the server.
- All UI text in .resx resource files (ru, uz, en).

## 11. Out of scope for version 1

Packages and night tariffs, messages to PCs, call-admin button, customer accounts, bookings, snacks/services, Telegram reports, game launcher, auto-update.
