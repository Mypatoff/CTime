# CTime (was: ClubControl)

Computer club PC lock + billing system for Windows 11. Full spec: SPEC.md (read only the sections a task needs).

## Stack
C# .NET 8. WPF for Server (admin panel + hosted ASP.NET Core/SignalR) and Client. SQLite + EF Core. xUnit tests.

## Projects
- ClubControl.Shared: DTOs, enums, contracts, constants
- ClubControl.Server: server + admin panel (tray app)
- ClubControl.Client: lock screen + timer on gaming PCs
- ClubControl.Shell: the game screen players see instead of the Windows desktop (only on PCs where it is ticked)
- ClubControl.Tests: billing maths and other cross-platform tests
- ClubControl.Server.Tests: SessionService tests on a real in-memory SQLite database (Windows only, references Server)

## Rules
- Work only on the current phase. Do not start the next phase.
- Keep code simple and readable; the owner is learning.
- Billing and session logic lives on the server and must have tests.
- Never disable the firewall or change Windows policies/registry shell. One exception (approved by the owner on 2026-12-23
  for the "game screen" that replaces explorer.exe for players): the `Shell` value under HKCU of the player's own Windows
  account may be set, only on PCs where the admin turned it on, and it must always be possible to undo. Never the
  machine-wide (HKLM) value, never policies, never kill explorer.exe to get back: ask it to close itself (`WindowsDesktop`), and restart
  the PC only if it does not (changed by the owner on 2026-12-23; before that it was always a restart).
  Firewall rules CTime adds: TCP 5050 and UDP 5051 on the server, and TCP 5052 on gaming PCs that send games (own program, local network only).
- If the same error happens twice, stop and explain instead of retrying.
- At the end of a phase: build, run tests, give a short summary (max 10 lines) and how to test manually.
- Version numbers: a release raises only the last number (0.1.0 -> 0.1.1 -> 0.1.2), also for new features. 0.2.0 was an exception (big new feature + new
  name); after 0.2.2 comes 0.2.3. Never raise the middle or first number unless the owner asks for it.
- Name: people see "CTime" (window titles, texts, installer, shortcuts, README). Everything a PC that already has the program looks for keeps the old name
  "ClubControl": .exe files, namespaces, install and ProgramData folders, database, startup tasks, firewall rules, mutexes, registry names and
  the update zips. Never rename those (it needs a helper program in the update that moves everything; the owner postponed that on 2026-12-23): "Update server" / "Update client" would break, or a club would start with an empty database. The GitHub
  project is now Mypatoff/CTime; servers up to v0.1.6 still ask for Mypatoff/ClubControl and GitHub forwards them, so never create a new project with that
  old name: it would end the forwarding.
- EF model changes (new/changed columns, relationships) must ship with their migration in the same
  change - never push a schema-affecting edit without one (caused a prod crash loop once already).

## Dev environment
- ClubControl.Shared and ClubControl.Tests are plain .NET - they build and run anywhere (Linux, Windows, mac).
- ClubControl.Server, ClubControl.Client and ClubControl.Shell target net8.0-windows (UseWPF/UseWindowsForms) and can
  only be built, run, or EF-migrated **on Windows**. There is no cross-platform workload for this -
  WPF/WinForms require the actual Windows SDK installer, not an addable `dotnet workload`. On a
  non-Windows box, changes to these two projects can only be reviewed by reading, not compiled or
  run - always build + manually click-test them on Windows (or this repo's GH Actions) before
  trusting them, especially anything touching XAML, EF migrations, or the login/session flow.

## Known follow-ups
- No restore-from-backup flow exists (by design, matches SPEC - restore is a manual file-copy while
  the server is stopped), and session reports export to CSV only (`ReportsWindow.OnExport`), no print.

## Progress
(Update this list at the end of each phase.)
- [x] Phase 1: skeleton, database, server connection, discovery
- [x] Phase 2: client lock screen and timer
- [x] Phase 3: settings, tariffs, billing logic
- [x] Phase 4: admin panel UI
- [x] Phase 5: power control, reports, backup, languages, install scripts
- [x] Phase 6: manual/non-networked resources (offline PCs, billiards - now generic named "Other" resources), free-form tariffs, context menus, split reports
- [x] Post-phase-6 fixes: tariff delete + tariff/resource-kind mismatch guard, report CSV export,
      duplicate-MainWindow-on-login bug (stray `StartupUri` racing the manual `MainWindow` creation),
      relaxed admin password policy (no more min-length/letter+digit rule), disabled PCs/billiards
      now actually disappear from the main panel (previously only excluded from bulk "all" actions)
- [x] Post-phase-6 change: automatic offline unlock replaced by the Ctrl+Shift+F12 staff-unlock password
      prompt on locked PCs (works with or without the server; new `Setting.ClientUnlockPasswordHash` +
      migration; `Setting.OfflineUnlockWaitSeconds` column is now unused but kept). Clicking empty space in
      the main panel now deselects. Debug-build client exit hook moved to Ctrl+Shift+F11.
- [x] Post-phase-6 fixes: client single-instance guard (`App.xaml.cs`), discovery retry loop now
      re-enumerates interfaces per try and survives exceptions instead of dying silently, and both
      app-wide unhandled-exception handlers plus that retry loop now log to
      `%ProgramData%\ClubControl\client-log.txt` (`ClientLog`) so unattended failures leave a trace.
- [x] Post-phase-6 feature: admin-triggered "Update client" (`CommandType.UpdateClient`,
      `PowerService.UpdateClientAsync`, `ClientUpdater` on the client). The server serves whatever
      build is zipped at `ClientUpdateFile.FilePath` over a plain HTTP GET
      (`NetworkConstants.ClientUpdateRoute`); a selected online PC downloads it, extracts to a temp
      folder, and hands the actual file swap + restart to a short PowerShell script (a running .exe
      can't overwrite its own files) before exiting. No automatic polling/version check by design -
      see README "Updating the client later". The command is signed per PC (`ClientUpdateAuth`, key =
      the PC's token hash) and the client checks signature + zip hash; the script (`ClientUpdateScript`
      in Shared, so it is unit-tested) backs up the install folder and rolls back if the new build
      writes no health marker (first successful heartbeat) in time. Clients report their build in
      `HeartbeatRequest.ClientVersion`; the server keeps it in memory only (no EF column) and shows it
      in the PC card tooltip.
- [x] Post-phase-6 change: main-panel card colours - red = offline, blue = connected and free,
      green = session running (prepay and postpay), orange = limit reached; no more greyed-out cards.
      Brush keys: `StateOfflineBrush` / `StateIdleBrush` / `StateRunningBrush` / `StateLimitBrush`.
- [x] Post-phase-6 change: Reports has a "Sessions" tab (`ReportsService.SessionLine`: which PC/other, start,
      end, duration, type, tariff, amount, items, note; also in the CSV), a Reports entry in the right-click
      menu, and the stop / payment windows show when each session started and how long it ran
      (`TimeText`, key `StopStartedFormat`).
- [x] Post-phase-6 fix: the "re-launch every 1 minute" scheduled-task trigger (survives Task Manager "End
      Task") now also reaches PCs installed before it existed: every client start runs `StartupTaskRepair`
      (script from `ClientTaskRepair` in Shared), which adds the repetition to the existing
      `ClubControl Client` task's logon trigger if missing. It lives in the new client build, not in
      `ClientUpdateScript`, because the update script is written by the OLD client being replaced.
      Not exercised against a real Task Scheduler task yet - check on one PC after the first update.
- [x] Post-phase-6 change: stopping a prepay session early now records only the money used
      (`BillingCalculator.PrepayIncomeOnEarlyStop` = paid - the refund shown in the stop window), so reports
      show the real income; a session that ran its full time stays fully paid. The stop window says
      "Refund" instead of "no refund" (`StopPrepayRefundNote`). This reverses the old "no refund" rule.
- [x] Post-phase-6 feature: "Update client" now reports its result. `ClientUpdateTracker` (Server, memory only,
      singleton) remembers which PCs were sent the command and judges from their heartbeats: new
      `ClientVersion` = updated, restart with the same version = unchanged, 5 minutes of nothing = no
      response (`OfflineMonitorService` checks). Shown as card state text (`PcRow.CardStateDisplay`,
      keys `UpdateCard*`) and as event-log lines (Warning for the two problem cases). No client change.
- [x] Post-phase-6 changes (admin panel): Reports now has `← Day | Week | Month →` instead of date pickers
      (arrows move one day and only work in Day mode); the Extend feature is removed completely (button, menu,
      `ExtendSessionWindow`, `SessionService.ExtendPrepay*`, `IsValidExtendIncrement` and their tests; old
      `EventType.SessionExtended` rows still display); window title bars follow the theme (`TitleBar`, DWM dark
      mode + Windows 11 caption colour, applied to every window on Loaded); the event log can be resized or hidden
      with a `GridSplitter` (height kept in `log-panel-height.txt`); the left toolbar wraps on narrow windows.
- [x] Post-phase-6 fix (robustness): the server no longer shuts down on an unexpected UI-thread error once it is up
      (`App` handlers: `ServerLog` to `server-log.txt`, same error at most once a minute, tray balloon at most every
      10 min; errors before `_startedUp` or on other threads still end it) and checks `club.db` at startup
      (`DatabaseHealth`: integrity check, restore the newest good backup only with the admin's OK, damaged file kept as
      `club_damaged_*.db`). The check opens the file normally, not read-only, so SQLite can finish a write that a power cut
      interrupted (the live DB runs in WAL mode). Checked against copies of the real club.db and newest backup.
- [x] Post-phase-6 change: the client update zip now lives next to the server program
      (`<server folder>\ClientUpdate\ClubControl.Client.zip`, `ClientUpdateFile.ServerFolderPath`), because that
      folder is writable by the server's Windows user (a file in ProgramData created by an elevated process may not
      be). A server in a protected folder falls back to the old `%ProgramData%` place (`LegacyPath`); when both
      exist the newer file is served. The installer (`installer/ClubControl.iss`) now proposes `C:\ClubControl`
      for the Server type via its own folder page (the built-in one is disabled, because the type is chosen
      after it) and gives `{app}\Server` Users-modify; the Client type keeps Program Files and is NOT made
      user-writable (it runs elevated at logon). An existing install keeps its folder. Tested silently with a
      renamed copy of the installer (server default folder + ACL, upgrade in place, client folder, uninstall);
      the interactive wizard pages were not clicked through.
- [x] Post-phase-6 feature: "Update server" button (`ServerUpdateWindow`, `ServerUpdater`, `ServerUpdateRelease` in
      Shared). Reads the rolling GitHub "latest" release (public repo, no token), downloads the server and
      client zips, verifies them against `SHA256SUMS.txt` (new Build workflow step), copies the client zip
      to `ClientUpdateFile.FilePath`, and swaps the server's own files with the same PowerShell script as
      the client update (`ClientUpdateScript.Build`: wait for exit, back up, robocopy, start, health marker,
      roll back). The server writes `server-healthy.flag` after the database upgrade, before the login
      prompt. Needs a user-writable install folder (not Program Files) and the admin password
      (`LoginMode.VerifyForUpdate`). Untested end to end: needs a release built with `SHA256SUMS.txt` and a
      second, newer build to update to - try "Update anyway" first on a spare copy.
- [x] Post-phase-6 fix: "Update client" on many PCs at once only updated one or two (all 30 PCs pulling the
      ~65 MB zip at the same moment overload the server's network and hit the client's download time
      limit). `PowerService.UpdateClientAsync` now sends the command one PC every `UpdateGap` (8 s); waiting
      PCs show "Waiting" (`ClientUpdateStatus.Waiting`), and `ClientUpdater` retries a failed download 3 times.
      The server side works with any client; the retry needs the new client build. Cause is inferred, not
      confirmed from a client-log.txt - check one failed PC's log if it still happens.
- [x] Post-phase-6 feature: staff unlock (Ctrl+Shift+F12) is now visible to the admin. The existing
      `ReportManualUnlock` hub call sets the PC to `PcState.ManualUnlocked` via
      `SessionService.MarkManualUnlockAsync` (only when it has no session): the card shows "Repair" (purple,
      `StateRepairBrush`) with 0 UZS and the top bar gets a Repair chip. Ends on a new session or when the PC
      reconnects (`BuildCurrentCommandAsync` locks it again). Server-only, current clients already report it.
- [x] Post-phase-6 change: `ResourceKind.Billiard` is now `ResourceKind.Other` (same stored value 1) and
      every non-computer resource has an admin-chosen `Pc.Name` ("Table 3", "PS5 room"; new column +
      `AddPcName` migration). The name shows on the card, in dialogs (`PcRow.Label`/`Strings.ResourceLabel`)
      and in reports.
- [x] Post-phase-6 change: free sessions removed (no Free menu item/window, no "Free minutes" in reports;
      `SessionType.Free` and `Session.IsFree` stay so old rows still display). Starting a prepay/postpay
      session now takes an optional note (`Session.Note`, shown in the card tooltip and event log).
- [x] Post-phase-6 fix: startup upgrades the database through `DatabaseUpgrade` (full copy to
      `Backups/club_before-upgrade_*.db` before pending migrations, clear message for a pre-migrations
      club.db instead of a crash), covered by `DatabaseUpgradeTests`.
- [x] Post-phase-6 feature: items bought during a session (`SessionExtra` table + `AddSessionExtras`
      migration; `SessionService.AddExtraAsync` / `RemoveExtraAsync` / `GetExtrasAsync`, `AddItemWindow`).
      Listed with the total in the postpay payment window and the prepay stop window, shown in the card
      tooltip, kept apart from `Session.AmountUzs` (so tariff min/max and prepaid time are unaffected) and
      totalled separately in Reports ("Items sold").
- [x] Post-phase-6 feature: `ClubControl-Setup.exe` (Inno Setup, `installer/ClubControl.iss`, built by
      `installer/build-installer.ps1` and the Build workflow): one installer with a Server/Client choice,
      firewall rules / kiosk startup task / uninstall cleanup, app icon `assets/ClubControl.ico` (also the
      exe and tray icon). Both apps are now published self-contained (the installer bundles .NET), so the
      "Update client" zip must be self-contained too. Tested here (silent): server and client install,
      upgrade over an existing install and uninstall all clean; setup is about 100 MB.
- [x] Post-phase-6 feature: "client missing" status. A PC whose heartbeats stopped for 2 minutes is probed on the
      network (`PcPowerProbe`: ARP lookup via `SendARP`, then ping; MAC must match the one it reported). If it
      answers twice in a row while no client is connected, `ClientMissingTracker` (memory only, no migration)
      flags it: pink card (`StateNoClientBrush`) with "No client", a top-bar chip, a tooltip and one Warning log
      line. `ClientMissingMonitorService` runs the checks (own loop, so slow probes never delay
      `OfflineMonitorService`); skipped for disabled/manual PCs, PCs mid "Update client", and the first 2 minutes
      after a server start. Server-only, works with the clients already installed. The ARP call was run against
      this dev PC's gateway; it is not yet seen on the club's real network (check with a PC whose client folder
      is renamed, and with a normal shutdown - that must stay red).
- [x] Post-phase-6 change: starting a session on a switched-off PC now sends Wake-on-LAN by itself
      (`StartSessionWindow.OnOk` -> `PowerService.WakeForSessionAsync`, rule in `PowerService.NeedsWakeUp`: networked
      computer, not connected, MAC known). One event-log line per start. The session is billed from the moment
      it is started, also while the PC boots (unchanged behaviour). Needs Wake-on-LAN enabled in the PC's BIOS/NIC;
      not yet tried on a real switched-off club PC (the existing "Turn on" button uses the same packet).
- [x] Post-phase-6 fix: event log lines now say which PC they are about. `MainWindow.FormatEvent` puts the PC label
      in front when the entry has a `PcId` and the message does not already name it (so "Postpay session started"
      becomes "PC #5: Postpay session started"; old entries too, nothing stored changes). Not unit-tested (private
      WPF window code); checked by building only.
- [x] Post-phase-6 fixes (robustness, from a code audit): (1) `UdpDiscoveryService` no longer dies when a client closes its
      socket before the reply arrives (Windows reports that on the server's NEXT receive; `UdpSockets.IgnoreUnreachableReplies`
      + a catch for `SocketException`; reproduced in `UdpSocketsTests`). (2) A client with a bad/lost token is no longer
      written to the event log every 5 s: `AuthRejectionTracker` logs it once per 10 min per PC and the card shows
      "Auth failed" (pink; the "No client" check skips such a PC). (3) The client shows no error dialogs any more (log
      only, `ClientLog.ErrorThrottled`; Debug builds still show them). (4) The event log is emptied at every admin log-on
      (`App.OnStartup`, before the host starts; sessions/reports untouched). Known and accepted by the owner: server
      serves clients only after the admin password is typed, static IP is set at install (clients never re-discover),
      second monitor plugged in while locked, backups on the same disk.
- [x] Post-phase-6 performance fix ("server gets slower and slower"): measured with 60k sessions + 150k events -
      the event log query the panel runs every second took 270 ms (full table sort), the running-sessions queries
      8-11 ms. New migration `AddQueryIndexes` (index on `EventLogEntries.TimestampUtc` and `Sessions.Status`) brings
      them to 2 ms and 2-4 ms. The panel also no longer rebuilds every card each second: `PcRow` is
      `INotifyPropertyChanged` and `CopyFrom` updates the card on screen in place (only changed cards redraw; the list
      is rebuilt only when the set/order of cards or the language changes); the event log list is re-read only when a
      newer event id exists; the snapshot and postpay tick load the tariffs once instead of once per session. The
      in-place card update is covered by `PcRowTests` but was not click-tested in the real window.
- [x] Post-phase-6 feature: working shifts ("Open shift" / "Close shift", `Shift` table + `Session.ShiftId` + `AddShifts`
      migration, `ShiftHelper`). One button on the main panel and a header chip show the state. Starting a session with no
      shift open opens one by itself; closing is refused while any session is still running (incl. one waiting to be
      paid). A shift nobody closed ends by itself once nothing has started or ended for 8 hours (`ShiftHelper.CloseIfIdleAsync`, run by
      `SessionMonitorService` every tick, so also right after a server restart; never while a session runs), at its last
      activity. Reports has a new "Shift" view (arrows walk between shifts, opens on the newest shift) that lists exactly the
      sessions started in that shift, also past midnight; Day/Week/Month are unchanged. Sessions from before shifts
      existed have no shift and only show in the calendar views. Covered by `ShiftTests`; the new window controls were
      checked by building only, not click-tested.
- [x] Post-phase-6 feature: **Bar** (shop) inside ClubControl, replacing the separate ShopKeeper program (SPEC 7a).
      New tables `BarProducts`, `BarSales`, `BarStockMovements` and `Setting.BarCupPriceUzs`, migration `AddBar`
      (create-table/add-column only). `BarService` (products, sell, cancel, unpaid, stock log), `BarImportService`
      (one-time import of a ShopKeeper `shop.db`), second main page `Views/BarView`, `UnpaidWindow` + the Unpaid chip in
      the main title row, `ProductWindow`, `AdjustStockWindow`, a "From the bar" tab in `AddItemWindow` (paid: also a
      session item; unpaid: bar sale only), a Bar tab in Reports, `EventType.BarSale/BarPaid`.
      `SessionService.RemoveExtraAsync` also cancels the bar sale an item came from. Written and checked on Linux with
      a scratch harness (the Server C# compiled against the WPF reference assemblies, `BarServiceTests`,
      `BarReportTests`, `BarImportTests` and the upgrade test run on SQLite); the XAML and the real window were NOT
      compiled or click-tested - build and click through the Bar page on Windows before releasing (Bar page, Unpaid
      chip and window, Add item > From the bar, Reports > Bar, the import with the real `shop.db`).
- [x] Bar reports per shift (migration `AddBarShifts`: `BarSale.ShiftId`/`PaidShiftId`, existing sales are given the shift that
      was open at their time by SQL in the migration; tested in `DatabaseUpgradeTests`). A sale opens a shift when none is
      open, bar activity keeps a shift from idle auto-close (`ShiftHelper.CloseIfIdleAsync`), Reports > Bar lists the last
      30 days of shifts (`ReportsService.GetBarShiftHistoryAsync`) instead of a day/week/month total. The Reports window
      change is XAML that was not compiled or click-tested.
      `BarCleanupService` (hosted service, daily) deletes bar sales and their stock lines older than those 30 days to keep the
      database small, except what is still owed; covered by `BarCleanupTests`.
- [x] Performance + robustness round (GitHub issues #3-#11, "server gets laggy"). Read from the code and tested; the first
      real-club measurement is still to come (see `SlowLog` below). (1) The panel refresh (`MainWindow.RefreshAsync`) loads its data
      on a worker thread (`Task.Run`) and shows it on the UI thread - `Microsoft.Data.Sqlite` async calls are really synchronous, so
      they used to freeze the window every second; never two refreshes at once. Only raw data crosses threads: `Strings` uses the
      UI thread's language, so rows/texts are built on the UI thread. The Reports window and Bar page load the same way
      (refresh tickets stop a slow old load overwriting a newer one); Bar loads products once. (2) `SlowLog` writes one
      "Slow" line to `server-log.txt` (at most once a minute per kind of work, >=150 ms: panel refresh, hub heartbeat, session and
      offline monitor ticks) plus a "Startup" line with table sizes - check it first on a "laggy" report. (3) Heartbeats no longer
      write the database every 5 s per PC: `HeartbeatTracker` (memory) keeps the last heartbeat, `Pc.LastHeartbeatUtc` is saved about
      once a minute and when a PC goes offline; `OfflineMonitorService.CheckAsync` reads three columns and uses the memory time.
      (4) `SessionService.EndExpiredPrepaySessionsAsync` queries only expired sessions; postpay clients get `UpdateSession` every 30 s
      (`PostpayUpdateThrottle`) instead of every 2 s (the limit check still runs every tick); the shift idle check runs every 30 s.
      (5) `PcRow.CopyFrom` has no reflection and a time/amount-only change redraws just `PrimaryDisplay` + `TooltipText`
      (`PcRowTests` checks by reflection that no stored field is forgotten). (6) Reports read projected columns, `AsNoTracking`.
      (7) `NewPcLimit`: at most 10 unassigned "New PC" rows; more heartbeats from unknown machine ids are ignored with one Warning per
      minute. (8) Migration `AddPcTariffForeignKey`: real FK `Pcs.TariffId -> Tariffs` (Restrict); a PC pointing at a deleted tariff is
      made a "new PC" (TariffId NULL) by the migration. EF note: deleting a tariff while a PC is *tracked* in the same context makes EF
      clear that PC's TariffId instead of failing; the database itself refuses (tested with a fresh context).
      Checked on Linux with a scratch harness (Server code + `ClubControl.Server.Tests` compiled against the WPF reference assemblies,
      WPF-only `PcRowBindingTests` excluded) and a compile-only check of the whole Server with generated XAML stubs; the XAML windows
      themselves were NOT run - click through the panel (selection by dragging, scrolling, an action while it refreshes), Reports
      (Day/Week/Month/Shift, fast clicking) and the Bar page on Windows before releasing.
- [x] Bar sale on a PC: paid/unpaid meaning fixed (v1.1.0). Paid (not ticked "Unpaid") = the client already paid, so it is only a
      bar sale and is NOT added to the session's bill. Unpaid = added to the bill as a `SessionExtra` (`BarSale.SessionExtraId`)
      and shown in red (`ExtraLine.IsUnpaid`) in the Add item, Stop (`ItemLineDisplay`) and Payment windows; stopping the session
      (`EndSessionEarlyAsync` -> `BarService.SettleSessionSalesAsync`) marks those sales paid. A prepay session that just runs out
      by itself does not settle them (nobody collected the bill), they stay in the Unpaid list. "Mark paid" in the Unpaid list while
      the session runs removes the item from the bill. No schema change. Tests in `BarServiceTests`; XAML not click-tested.
- [x] Real version number: `Directory.Build.props` holds `<Version>` (0.1.0; numbering restarted from 0.1.0 after v1.1.8); the assembly reports "0.1.0+<commit>", the installer
      uses it, and pushing a `vX.Y.Z` tag makes a versioned GitHub release (the rolling "latest" release is unchanged and is still
      what "Update server" reads). Bump the number in that one file only when the owner decides to cut a release (not per commit), bundling several changes.
- [x] Toolbar "Sell" button right after "Add item" (`SellWindow`): a counter sale not connected to any PC (product, quantity, cups,
      optional Unpaid + comment; stays open for several sales; same `BarService.SellAsync` with no session). Copy of the "From the bar"
      tab of `AddItemWindow` without the PC part. Compiled with XAML stubs only, not click-tested.
- [x] Main-panel action bar is always one row (`MainWindow.FitToolbar`): when the window is narrow the whole bar (buttons and text)
      shrinks smoothly with a `LayoutTransform` scale; only below 50 % (unreadable) do the buttons show just their icon (text in the
      tooltip). Labels go through `SetToolbarLabel`. Compiled with XAML stubs only; resize the real window to check.
- [x] Double-click on a card in the main panel opens the Start window for it (v1.1.5; `MainWindow.PcList_MouseDoubleClick`, same as
      pressing Enter, so a PC that is busy / has no tariff gets the same "not ready to start" message). Ctrl/Shift double-clicks and
      double-clicks on empty space do nothing. Not compiled here (WPF) and not click-tested - the GitHub Actions build checks it compiles.
- [x] Clients never see a session's price (v1.1.6): the lock screen shows no price per hour and the timer shows no running cost
      (postpay shows elapsed time only). The numbers are still sent to the client because the offline cost-limit lock needs them.
      Not compiled here (WPF) - the GitHub Actions build checks it compiles.
- [x] Post-phase-6 change: the Bar no longer counts stock. Selling never checks or changes how many are left; removed the stock
      column, "Adjust stock" button/window, the Stock log tab and the starting-stock box; product lines show only name + price;
      cancelling a sale no longer "puts stock back"; the ShopKeeper import skips stock levels and the old stock log. No schema
      change on purpose (no migration): `BarProduct.Stock` and the `BarStockMovements` table stay in the database unused (like
      `OfflineUnlockWaitSeconds`), and `BarCleanupService` still purges old stock-log rows. Server logic and tests were run on Linux
      in a scratch harness (60 tests pass); the XAML/WPF files (BarView, ProductWindow, AddItemWindow, SellWindow, resx) were NOT
      compiled or click-tested - build on Windows and click through the Bar page, Products tab, Sell and Add item windows.
- [x] Post-phase-6 changes (PC identity): (1) Settings > Computers "Delete" now works for PCs with history: they are kept as
      "*Old PC 6" (`PcRetirement.RemoveAsync`: renamed, number/token cleared, new random machine id, disabled, hidden from the grid;
      `NewPcLimit` and `Strings.ResourceLabel`/Reports know the prefix), a PC without sessions is still removed completely, a running
      session blocks it. (2) Windows reinstall: typing the old PC's number on the new "New PC" row asks "same computer?" and on Yes
      the old row takes over the new machine id (`PcRetirement.TakeOverAsync`, called from `SettingsWindow.OnSave`), keeping number,
      tariff and history. No schema change, no migration. Service logic covered by `PcRetirementTests` (run on Linux, 73 tests
      pass in the scratch harness); `SettingsWindow` / `ReportsWindow` / resx edits were NOT compiled or click-tested - build on
      Windows, delete a PC with history, then reinstall-simulate by changing a test client's machine id.
- [x] Post-phase-6 change (PC name from the installer): the client installer (and `install-client.ps1 -PcName`, `/PcName=` for silent
      installs) asks for a short name ("no23") and saves it as UTF-8 in `%ProgramData%\ClubControl\client-name.txt`
      (`ClientName` in Shared: file name, 32-char limit, `Clean`). `ClientNameStore` (Client) reads it on every heartbeat and
      `MachineIdentity.GetHostname` sends it as `HeartbeatRequest.Hostname`, falling back to the Windows computer name. The name travels
      in the existing Hostname field on purpose: **no migration, no DTO/protocol change**, so old clients with a new server and new
      clients with an old server both work. Server: `PcRow.Hostname`; `CardTitle` shows it for a computer without a number instead of
      "–" (the title is already `MaxWidth=78` + ellipsis), the tooltip lists it for every computer, Settings' existing read-only
      Hostname column is now labelled "PC name" (English; uz/ru already said computer name). An empty name in the installer changes
      nothing, so updating over an existing install keeps the name. The installer writes the file through PowerShell (Inno's own
      `SaveStringToFile` is ANSI, which would garble Cyrillic/Uzbek names). Tests: `ClientNameTests` (run on Linux, 230 pass) and
      new `PcRowTests` (card title, tooltip, redraw). Checked on a Windows 11 VM (.NET 8 SDK + Inno Setup 6.7.4): `ClubControl.Tests`,
      `ClubControl.Server.Tests` (compiles the WPF server, runs `PcRowTests`) and the Client build pass; `ClubControl.iss` compiles; a
      silent `/TYPE=client /PcName="<Cyrillic> no23"` install writes the name as UTF-8 and it reads back intact; an update without
      `/PcName` keeps it; the startup task is created and uninstall removes it. NOT checked: the interactive wizard page, the card in a
      running admin panel, a client and server talking to each other, and `/DIR=` (it was not honoured for the client in one run that
      also had a test-script quoting bug - unclear whether that is old behaviour).
- [x] Post-phase-6 change: the launcher / "client as Windows shell" feature is erased completely (it caused too many bugs, the owner is not
      doing it). Gone: the launcher windows and code, `ShellSwitcher`, the toolbar button, `ClientSettingsDto.LauncherMode`, the
      `LegacyShellCleanup` / `LegacyShell` clean-up that used to remove a leftover `Shell` registry value, and the README/SPEC sections.
      `Setting.LauncherMode` is dropped by migration `RemoveLauncherMode` (`AddLauncherMode` stays in the history, so old databases still
      upgrade; covered by `DatabaseUpgradeTests`). The client never touches the `Shell` registry value any more. A PC that was ever run
      in launcher mode (builds of main from 49fd20e on, shown as 0.1.1+..., and v0.1.2) and still has no desktop needs its per-user `Shell` value removed by
      hand: delete `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Winlogon\Shell` for the player account. Leftover files
      `launcher-icons.json` / `shell-switch.txt` in ProgramData are harmless. Not compiled here (WPF): the GitHub build checks it.
- [x] Post-phase-6 fix: "Update client" raced the scheduled task that relaunches the client every minute. In the gap between the
      old client exiting and the new files being copied, the task could start the OLD build, which locked its files (robocopy
      had no retry limit, so the script could hang), exited the new build on the single-instance mutex and still wrote the
      health marker - the PC stayed on the old version. Now `ClientUpdateScript.Build(singleInstanceMutexName:)` takes the
      client's single-instance mutex (`ClientUpdateScript.ClientSingleInstanceMutexName`, also used by `App`) once the old
      process has exited, stops any already-relaunched old process, releases it only right before it starts a client itself,
      and every robocopy has `/R:5 /W:2`. Server update is unchanged (no mutex name). The script is written by the OLD client,
      so PCs need one more update with the previous behaviour before they get this protection. Script text covered by
      `ClientUpdateScriptTests` (296 pass on Linux); never run in real PowerShell - try "Update client" on a spare PC.
- [x] Post-phase-6 fixes (code review round 1, client/server robustness): client ends its process if startup fails (so the 1-minute task
      restarts it instead of a zombie holding the mutex with no lock screen), retries creating the server connection, restarts it if SignalR
      reports `Closed`, runs the update's hash/unzip off the UI thread, re-installs its keyboard hook every 30 s while locked, re-arms auto-shutdown
      after a self-lock, and falls back to the NIC address when there is no default gateway; the hub resyncs a client whose connection was
      replaced (short network blip); deleting a PC keeps it when a moved session still has segments on it; a Windows-reinstall takeover leaves the
      row offline so the next heartbeat resyncs; one failing session no longer aborts a whole monitor tick. Windows-only code: not compiled here.
- [x] Post-phase-6 fixes (code review round 1, admin panel): Stop / Paid end the session at the moment the window computed its amount
      (`ActiveSessionSnapshot.AtUtc` -> `EndSessionEarlyAsync(guid, atUtc)`), so the recorded amount/refund is what the admin saw and
      collected. Settings: deleting a tariff lets go of deleted ("*Old PC") rows that still pointed at it, Delete PC runs in its own
      DbContext (no longer saves unchecked edits), Save is guarded and shows errors. `SaleClickGuard` stops a double click recording two
      sales; one power action at a time; CSV export reports a locked file; the hidden main window no longer refreshes every second;
      shutdown waits (max 10 s) for the host. Windows-only code: compiled by the GitHub build only, not click-tested.
- [x] Post-phase-6 change: the postpay payment window and the prepay stop window read their numbers again every second
      (`PostpayPaymentWindow` timer, `StopPrepayWindow` + `StopPrepayData` reload callback), so the amount on screen keeps rising
      (postpay) or the refund keeps shrinking (prepay) while the admin counts cash; Paid / Stop end the session at the moment of
      what is on screen (`EndSessionEarlyAsync(guid, atUtc)`), so there is no unbilled waiting time and no mismatch.
      Windows-only code: compiled by the GitHub build only, not click-tested.
- [x] Post-phase-6 feature: **admin and staff** (SPEC 7b). One shared staff account in Settings > Staff (admin only):
      `Setting.StaffLogin` / `Setting.StaffPasswordHash` + migration `AddStaffAccount` (hand-written, snapshot updated). Rules in
      `StaffAccount` (Shared: `Authenticate`, `Validate`, reserved login `admin`, 32 chars), current role in `Security/CurrentUser`.
      Once a staff account exists the login window has a Login box (`admin` or the staff login; no staff account = password only,
      as before). Staff get no Settings / Update server / Update client (hidden by `MainWindow.ApplyRole`, plus guards in the
      handlers), no Bar Products tab (`BarView.ApplyRole`), and Reports show only the newest shift (`ReportsWindow(currentShiftOnly)`,
      also the Bar tab and the CSV). Staff may cancel bar sales and remove items (owner's decision). "Log out (Admin/Staff)" button:
      hides the panel and asks the next login (`App.LogOutAsync`, `LoginMode.SwitchUser`); the server keeps running; tray "Open panel"
      asks for a login while logged out. Each login writes an `EventType.LoggedIn` line; the event log is still emptied only at server
      start. New test `Every_model_change_has_a_migration` (`HasPendingModelChanges`; proven to fail with the old snapshot). Checked on
      Linux: `ClubControl.Tests` 248 pass (`StaffAccountTests`); the whole Server compiled with 0 errors/warnings against the WPF
      reference assemblies with generated XAML stubs, and `ClubControl.Server.Tests` (minus WPF-only `PcRowBindingTests`) 193 pass on
      an ASP.NET Core 8.0.33 runtime. The XAML (Login, Settings > Staff, Log out button) was NOT compiled or click-tested - on Windows:
      log in as admin with no staff account (no Login box), create a staff account, log out, log in as staff (no Settings / Update /
      Products, Reports = one shift), log out, cancel, reopen from the tray.
- [x] Post-phase-6 feature: **Processes on a PC** (SPEC 7c). Right-click a connected computer > Processes (`ProcessesWindow`, admin and
      staff): the PC's processes (apps by default, "Show background processes" for all; `ProcessListView` in Shared) and "End process"
      for the selected one (Yes/No, then the list reloads; `ProcessEnded` event-log line). Uses SignalR **client results** - the server asks
      and waits (`RemoteProcessService.AskAsync`, 10 s; `HubMethodNames.GetProcesses` / `EndProcess`), the client answers
      (`ServerConnection` handlers -> `RunningProcesses`); no new hub method, PCs still can only call Heartbeat / ReportManualUnlock. The
      client refuses `ProcessNameList.IsProtected` names (same list as the after-session closer, incl. explorer) and itself, and checks
      that the id still has the same name (Windows reuses ids). No migration. Two bugs found by a real end-to-end run and fixed: (1)
      SignalR's default 32 KB message limit is smaller than a full list (~120 bytes per process, ~48 KB for 400) and an over-limit
      answer closes the PC's connection -> `MaximumReceiveMessageSize` = 512 KB in `App`; (2) SignalR reports its own timeout as
      `HubException("Invocation canceled by the server")`, so `AskAsync` turns it into `TimeoutException`. An old client answers at once
      with `HubException("Client didn't provide a result.")` -> the window says to update the client. Checked on Linux: Server and
      Client compiled (WPF reference assemblies + XAML stubs, 0 errors/warnings); `ClubControl.Tests` 265 pass (`ProcessListViewTests`),
      `ClubControl.Server.Tests` 193 pass; and a scratch end-to-end run (real Kestrel SignalR server, the real `RemoteProcessService`,
      .NET SignalR clients with the same handlers running the real `RunningProcesses`) passed 15/15: list of 401 processes, protected
      self, PID-reuse refusal, end + event-log line, not connected, old client, timeout. NOT checked: Windows-only parts (`MainWindowHandle`
      / window titles, which processes Windows lets an elevated client end) and the XAML window - on Windows, Update client on one PC, then
      Processes on it, End a game, try a grey one, and open Processes on a PC with the old client.
- [x] Post-phase-6 change: **Ctrl+Shift+F12 also closes Repair.** In Repair the client keeps its keyboard hook, only to hear the hotkey
      (no keys are blocked): pressing it again locks the PC without a password, back to the lock screen it was opened from (a PC at its
      cost limit shows "Limit reached" again). `HotkeyRepeatFilter` (Shared) makes a held key one press, else the repeat would open the
      unlock prompt right after locking. The client reports it with the new hub call `ReportRepairEnded` (same token check, only turns
      Repair into Locked: `SessionService.EndManualUnlockAsync`, one conditional UPDATE so a session started meanwhile wins) and the log
      gets an `EventType.RepairEnded` line; reports made offline are kept in order and sent on reconnect. No migration. Update the server
      first: an old server does not know the call, the PC still locks but its card stays "Repair" until the next session or reconnect.
      Checked on Linux: `ClubControl.Tests` 268 pass; Client and Server compile against the WPF reference assemblies with XAML stubs;
      `ClubControl.Server.Tests` (minus WPF-only `PcRowBindingTests`) 200 pass; the real `ServerConnection` against an old and a new hub.
      NOT checked on Windows: the hotkey itself - unlock a PC, press it again (also hold it), and look at the card.
- [x] **Game screen instead of explorer.exe** (SPEC 7d; released in v0.2.0 on 2026-12-23 after the owner tried it on Windows VMs). The
      owner chose to test when it was finished instead of running `scripts/game-screen-test/` first (that kit still works on its own).
      New program `ClubControl.Shell` (published into the client's folder; shares source files with the client by link), rules in
      Shared (`GameScreenPlan`, `ProgramRules`, `ShellCommand`, `GameEntries`, `GameScreenConfig`, `NormalRightsTask`), client side in
      `GameScreen` (on/off, keep alive, repair desktop), `ProgramBlocker`, `ChooseGamesWindow`. Server: `Pc.GameScreen` tick,
      `Setting.BlockedProgramsCsv`, migration `AddGameScreen`, `ClientSettingsDto.GameScreen` (null = not told: leave the PC as it is).
      Remember when changing it: (1) the client runs with the highest rights, so it must never start a game, the game screen or explorer
      directly - only through `NormalRights` (a "Limited" scheduled task with normal priority); (2) our own PowerShell runs without a window,
      because PowerShell windows are closed on these PCs; (3) the update script ends the game screen with taskkill (exit code 1), since
      Windows starts a shell again that ended with another code; (4) the `Shell` value is removed only while the repair desktop opens,
      and put back as soon as the taskbar is there. (5) Ctrl+Shift+F12 also works during a session on these PCs: `AppController._repairDuringSession` is a flag next to the session state,
      never a state of its own, so the session, its timer and its price are not touched; the server repeats the session about every 30 s
      (`UpdateSession`) and that must not end the repair. (6) Closing a repair does not restart the PC (`GameScreen.ReturnAsync`): Shell value back first,
      programs staff opened are ended (`RepairPrograms`), explorer is asked to close (Restart Manager, then the undocumented Exit Explorer
      message), the game screen starts; only if that fails the PC restarts (asked first when a session runs). A player who comes meanwhile
      waits behind the lock screen (`AppController._waitingPlayer`). (7) Until staff save a choice the
      games come from the desktop shortcuts (`GameScreen.FollowDesktop`, `GameScreenConfig.GamesFromDesktop`); that list must stay stricter
      than what staff may choose, or a player could make a download a "game". (8) The look of the lock screen, game screen, timer and
      notices (2026-12-23) lives in `ClubControl.Client/Look` (linked into the Shell), its maths in Shared (`PlayerScreen`, `GameShelves`,
      `IconPixels`, `GameHover`, tested by `PlayerScreenTests`); the mouse selects a game, not a click; endless animations only with a graphics card and never behind a game. The real XAML was compiled
      on Linux and every window was rendered there through Proton (WPF without a screen, stand-in fonts and icons), not yet seen on Windows:
      real icons (`IconLoader.LoadLarge`), the large timer, a real mouse. Checked on Linux: `ClubControl.Tests` 383 pass;
      `ClubControl.Server.Tests` (minus WPF-only `PcRowBindingTests`) 204 pass, incl. the migration. The GitHub build of 2026-12-22 compiled
      everything for real (XAML, installer) and the game screen came up on a Windows 11 VM (2026-12-23). NOT checked yet: repair (also
      during a session), closing it without a restart (does Windows 11 let explorer go, and does it stay away?), blocking, games, "Update client", uninstall - README "Test list for the first PC". The server does not show when a PC gave up (client-log.txt only).
- [x] **New name CTime** (v0.2.0; the owner chose it on 2026-12-23): only what people see, see Rules. The setup file is `CTime-Setup.exe`; an
      update over an old install keeps its folder and replaces the old shortcuts (`[InstallDelete]`). A club that never typed its own club name keeps
      "ClubControl" on its screens until it does (Settings > General); only new installs start with "CTime".
      Checked on Linux: `ClubControl.Tests` 383 and `ClubControl.Server.Tests` (minus WPF-only `PcRowBindingTests`) 206 pass, all three programs compile, and small old/new
      server setups run over each other in Wine (shortcuts replaced, folder kept, "CTime" in the Windows app list). Not seen on real Windows yet.
- [ ] Fix (released in v0.2.1 on 2026-12-23): two ways a PC could miss "Update client". (1) The client could restart the PC for the game screen
      (just ticked or unticked, locked and idle), or switch it off by auto-shutdown, while the update was still downloading; `ClientUpdater.IsRunning` now holds
      both back. (2) A PC that was not connected when its turn came was skipped without a word; now it shows as failed and gets a Warning line
      (`ClientUpdateTracker.Missed`). Found by reading the code after the owner said some PCs did not update; NOT confirmed as the cause (no client-log.txt seen).
      Tests: `ClientUpdateTrackerTests`; client part only compiled. PCs need one more update with the old behaviour before (1) protects them.
- [ ] **Send games to other PCs + Install Visual C++ and DirectX** (SPEC 7e; released in v0.2.1 on 2026-12-23 without a try on real gaming PCs first, the owner's decision). Engine in
      `ClubControl.Shared/Games` (plain .NET, tested with real files and sockets), Windows parts in the client's `GamePc`, the job for the whole club in the server's
      `Services/Games/GameJobService` (memory only, all bookkeeping on one exclusive scheduler), windows `SendGamesWindow`, `GameJobWindow`, `ChoosePcsWindow`. No migration.
      Remember when changing it: (1) `IGamePc` / `IPcLink` exist so that `TestPc` can play a whole club in one test; (2) an installer is never ended halfway; (3) the checksums of
      the 13 Microsoft files are built in (`GameHelpers`), a changed file needs a valid Microsoft signature; (4) texts of states and problems are looked up by enum name (`GameTexts`), so
      a new enum value needs a text in all three languages (`GameTextsTests` checks); (5) the client is elevated and players may write in `C:\Games`: every path there goes
      through `GameFolder.RefuseLinks` before it is read, written or deleted, and nothing elevated is started from a folder players can write to.
      Also: "Update server" / "Update client" moved from the toolbar to Settings > Maintenance (the owner: too many buttons), and the toolbar no longer cuts off its last button when a
      label gets longer after the window opened (`InvalidateAll`).
      Checked on Linux: `ClubControl.Tests` 436 and `ClubControl.Server.Tests` (minus WPF-only `PcRowBindingTests`) pass, also after an independent code review whose ten findings were fixed; a scratch end-to-end run with real SignalR and the real client connection
      (7 PCs, 901 files, one connection lost in the middle, one old client); the real XAML compiled and the windows rendered in Wine; in Wine also the shortcuts and a silent install of
      all 13 Microsoft packages through `GamePc`. NOT checked on real Windows: Defender scan, firewall rule, a big game over a real network, the client's own admin rights, the game
      screen showing a new game - README "Test list for sending games".
- [ ] Fix (released in v0.2.2 on 2026-12-23): the game screen started a shortcut with an empty "Start in" in its own folder (explorer.exe's replacement runs in System32), so an old
      game could miss its files; found after the owner saw no maps in CS 1.6, NOT confirmed as the cause. `GameEntries.StartFolder` (tested), `ShortcutTarget.Read`;
      each game's first start is written to game-screen-log.txt. The client part was only compiled on Linux.
- [ ] **Update available** chip (released in v0.2.2 on 2026-12-23). `UpdateNotice` asks GitHub once a day; admin only. "Update server" now reads
      `releases/latest` (the newest `vX.Y.Z` release) and compares version numbers, not commits; the rolling "latest" release is only
      for manual downloads. A release therefore needs its tag (the Build workflow checks it matches `Directory.Build.props`), and
      must not be marked pre-release. `ServerUpdateRelease.CanInstall`: only a newer release, or exactly the same build ("Built from commit"
      line that the workflow writes into the release text - keep it); a build of main has the last release's number but newer code.
      Checked on Linux: `ClubControl.Tests`, the Server compiled with XAML stubs, the real check against GitHub. The XAML was not compiled or click-tested.
- [ ] **Web window on the game screen** (SPEC 7d; released in v0.2.2 on 2026-12-23 without a try with a real launcher first, the owner's decision; the owner asked for FACEIT first ("like an app that has no + button"), then for every program that opens a browser, both on
      2026-12-23). `ProgramBlocker` closes the browser, reads the page from its command line (`ProcessCommandLine`) and sends it through `WebWindowPipe` to the game screen, which shows it in
      `WebWindow` (WebView2, package `Microsoft.Web.WebView2`, only in the Shell project). `WebWindowRules` says which pages may open at all and lists the logins; `WebVisit` follows one visit and
      decides about every page change (both Shared, tested).
      Remember when changing it: (1) the window is the Shell program a second time (`--web-window`, addresses through its standard input), told apart by the thread name in WPF's window class
      (`TopWindows.IsWebWindow`), so everything that looks for the game screen's windows must use `TopWindows`; (2) a site is added to a visit only when a program or its page asks for it, never after a click;
      WebView2 reports pages the window opens itself as clicks too, so the first navigation is known by its number; (3) a login that does not work: look for "Not opened:" in game-screen-log.txt and
      add that host to `Logins` (with paths when the rest of the site has links or search); (4) private mode and closing at the lock screen keep one player's account from the next;
      (5) file dialogs are stopped twice, by a script in the page and by `TopWindows.CloseDialogs`. No server change, no migration, works with any server.
      Checked on Linux: the rules, the real XAML compiled, in Wine the way from a started browser to the window, the window behind a full-screen game, links to programs and closing a file dialog, the
      script in Chrome. NOT checked: anything WebView2 itself does (Wine cannot show it), so also none of the refusals inside the window, and no real login of any launcher: the list of logins is
      from general knowledge (every host exists) - README "Test list for the first PC". `ProcessCommandLineTests` runs only in the GitHub build.
- [ ] **Bug search of 2026-12-23** (released in v0.2.2): the whole program was read by four reviewers, what they found was checked in the code, and the clear mistakes were fixed.
      Lock screen: Alt+Space > Close put it away (`LockWindow.CloseForReal`, `WindowPlacement.RemoveWindowMenu`; proven in Wine before and after); it kept the size of a game's resolution
      (`AppController.FitLockWindowsToScreens`); restart / shut down use `/f`; no auto-shutdown within 15 minutes after a repair that a reconnect ended; a session that ended while the PC was
      disconnected now gets its after-session action.
      Updates: the script is saved with a BOM (`ClientUpdateScript.Save`), because Windows PowerShell reads it wrongly without one: with a Cyrillic Windows user name "Update client" and "Update server" could
      not work. The OLD client writes the script, so such a PC needs one update by hand. The way back to the old build holds the mutex too; setup switches the startup task off while it replaces files.
      Panel: "apply to ALL" did nothing (`_shownRows`); the language fell back to the one of Windows (`Strings.Culture`); a new tariff can be given to a PC before Save; one PC with a strange MAC
      address no longer stops "Turn on" for the others; Settings reach PCs that came online while the window was open.
      Money: a PC that came back online while the Stop window was open was never locked (new scope in `OnStop`); a prepay session that runs out leaves its unpaid items as debts
      (`SessionService.KeepUnpaidItemsAsync`).
      Sending games: a PC that says "not now" is left alone for 15 s instead of blocking all (`NotNowPause`); other PCs go on sending when the first one restarted; a game that keeps changing is given up after 3
      tries; what cannot be sent is a Warning in the log and no longer "Done"; `GameReceiver` checks the received files and the player once more before the first move; a linked folder is refused.
      Known and left as it is (needs the owner's decision or a migration): changing a tariff changes the price of postpay sessions that are running; an unpaid bar item on a PC's bill is in "Items sold" and in the bar
      income; "By tariff" uses the PC's tariff of today; a clock jump on the server is billed as playing time; report hours include the time locked at the limit.
      Checked on Linux: `ClubControl.Tests` 455 and `ClubControl.Server.Tests` 237 (minus WPF-only `PcRowBindingTests`) pass, all three programs compile with their real XAML, the setup script compiles, the
      update script was run with stand-ins for its commands. NOT checked: anything on real Windows, the setup, the resolution change.
- [ ] **Games started by a .bat / .cmd** (released in v0.2.2; the owner asked for it on 2026-12-23, right after the first build of that release, so the tag was moved once). `ScriptFile` (Shared) starts them without a window: the default terminal of Windows 11 is
      Windows Terminal, which would give a player a command line and which `ProgramBlocker` closes together with the script. The rules for blocked programs did not change. A script that asks something cannot
      be answered. `ShortcutTarget` now also reads shortcuts to scripts, so "Send games" sends them too (a PC with an older client leaves that shortcut out). `LogonPrograms` skips scripts in the Startup folder on purpose.
      Checked on Linux: `ClubControl.Tests`, and in Wine the way from a desktop shortcut to the running game (folder, arguments, no window). `ScriptFileTests` runs real scripts, only in the GitHub build. Not seen on real Windows.
- [ ] Fix (released in v0.2.3 on 2026-12-24): PCs stuck on 0.1.1+15586f9 (7 PCs on 2026-12-23) do not take "Update client" because the old launcher is still on there: Windows runs the old client as
      its shell, probably without admin rights, and starts it again while its files are replaced. Servers since v0.1.3 never told them to switch it off. The server now always sends
      `ClientSettingsDto.LauncherMode = false` (read only by those old clients; keep the name): locked and idle, they remove their own `Shell` value and restart once, and then
      "Update client" can work. Not certain on every PC: the old client first writes `shell-switch.txt` in ProgramData, which a client without admin rights may not be allowed to do;
      then remove the value by hand. Checked on Linux: the old build's own code (15586f9) decides to switch on this message, `ClientSettingsCommandTests`. NOT checked on a real PC.
- [ ] **Win+D on the game screen** (released in v0.2.3 on 2026-12-24, asked by the owner, without a try on Windows). `WinDKey` (RegisterHotKey in the Shell) +
      `OpenWindows.MinimizeAll` / `Restore`: a second press brings the windows back. The key is given up before the repair's explorer starts.
      Compiled on Linux, NOT tried on Windows.
- [ ] **Send games also from Program Files** (released in v0.2.4 on 2026-12-25 without a try on Windows; asked by the owner). `GameRoots` (Shared): C:\Games and both Program Files. A game's id is
      its folder name, or "ProgramFiles:Name" / "ProgramFilesX86:Name" (older clients refuse those, so PCs need "Update client"). Half-copied files wait in the same
      root, never in C:\Games. Windows / Microsoft (not "Microsoft Games") / driver folders and CTime's own are neither listed nor accepted. No migration.
      Windows parts not tried on Windows.
