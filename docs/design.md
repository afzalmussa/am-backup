# AM Backup: design decisions

The agreed plan is kept outside the repository. This file records the decisions made while building it, so they're not lost in chat history. Update it whenever a decision changes.

## Agreed before phase 1 (28 December 2026)

**Name and repository.** AM Backup, in `afzalmussa/am-backup`.

**What it is.** A file backup that keeps a copy of the person's files up to date on a USB drive or external hard drive. Not a whole-PC image: an image needs administrator rights and is far harder to get right.

**Free and Pro.** Free: backing up when you click, only copying what changed, checking every copy, keeping files deleted from the PC, getting files back, and the "last backed up" reminder. Pro (£29.99 one-off, 3 PCs): backing up by itself, every older version of changed files, a second drive or a network drive, and a password on the backup. Older versions are Pro only. Getting files back is always free.

**Phases.** 1 First backup. 2 Older versions. 3 Get files back. 4 Home screen and extras (Outlook email, bookmarks, game saves, full drive warning). 5 Licensing. 6 Pro features. 7 Release.

**Shape of the solution.** Follows AM New PC: a Core project with no Windows APIs, tested on Linux in CI, a Windows project for the real services, and the WPF app. The folder scanner, drive list, space check, logging, wording rules, theme and the message and question windows are copied from AM New PC rather than shared.

## The rules

These are built into the code, not just the screens.

| Rule | Where |
| --- | --- |
| Never change or delete anything on the PC | `FolderScanner` only reads. `BackupWriterTests.Never_changes_anything_on_the_PC`. |
| Never lose a good copy | A new copy is written as `.partial`, read back and compared with the original's fingerprint, and only then takes the place of the old copy (`SafeCopy.CopyAndCheck`). |
| Files deleted from the PC stay in the backup | `BackupPlanner` marks them `onPc: false` in the details file. Nothing is removed from `Latest`. |
| Ask before starting | The question box's default button is **Not now**. |
| Never handle passwords | Nothing reads browser passwords, Wi-Fi keys or saved sign-ins. |
| Calm, plain wording | `WordingRules`. `RepositoryWordingTests` checks every screen and string. |
| Log everything | `%LocalAppData%\AMSoftware\Backup\logs`, one file a day. |
| Test mode | `--dry-run` writes nothing to the drive. |

## Phase 1: First backup

**Never runs as administrator.** The manifest asks for `asInvoker`, so it always backs up the person using the PC.

**Layout.** `<drive>\AM Backup\<PC name> (<user name>)\` holds `Latest\`, with one folder per source folder in the same shape as on the PC, plus `backup-details.json` and `About this backup.txt`. Plain folders, so the files open on any PC without the app. One folder per person per PC, so two people sharing a PC, or two PCs sharing a drive, never mix. A copy of the app goes in `AM Backup\` once.

**Only what changed.** Built into phase 1 rather than phase 2, because a backup that copies everything every time is no use. A file is unchanged when its size and date match the details file (within 2 seconds, because FAT drives round times) and its copy is still in `Latest`. A missing copy is copied again. A damaged or missing details file means everything is checked and copied again.

**Changed files in the free version.** The new copy replaces the old one in `Latest`, after it's been checked. Older versions (phase 2) are Pro.

**Unticked folders.** Unticking a folder doesn't count as deleting its files: they stay in the backup and stay marked as on the PC.

**OneDrive folders.** Ticked like any other. Files kept only online aren't on the PC, so they're left out and the note says so. Reading them would download them.

**What's left out.** Program shortcuts (`.lnk`), `desktop.ini`, `Thumbs.db`, Office's `~$` lock files and linked folders, as in AM New PC.

**Space.** Only new and changed files need room, plus 300 MB and 32 KB a file spare. FAT32 drives can't hold a file of 4 GB or more: those files are named before the backup starts and left out.

**Stopping part way.** `The last backup didn't finish.txt` sits in the folder until a backup finishes. The details file is saved every 30 seconds while copying, so a stopped or unplugged backup carries on next time instead of starting again. Half-copied `.partial` files are cleared next time.

**Choosing the drive.** If only one drive is plugged in it's chosen. Otherwise the drive that already holds this person's backup is chosen. The screen says when this PC was last backed up to the chosen drive.

**Sleep.** The PC is kept awake while a backup runs.

## Phase 2: Older versions

**Where they go.** When a changed file's new copy has been checked, the old copy moves from `Latest` to `Older versions\<when the old copy was made>\<folder>\<path>`, such as `Older versions\2026-12-27 1530\Desktop\letter.txt`. Each dated folder holds files as they were backed up then, so it reads like a snapshot. It's a move on the same drive, so nothing is copied and the old copy is never at risk. If something is already at that name, a number is added, as in `letter (2).txt`.

**Listed in the details file.** `olderVersions` records each one with its fingerprint, when it was made, when it was replaced and where it is, for Get files back (phase 3).

**Pro only.** `BackupRequest.KeepOlderVersions` turns it on. It stays off until the licence is in (phase 5) and is switched on for Pro in phase 6. Without it, the checked new copy replaces the old one, as in phase 1.

**Deleted files.** Not moved: they stay in `Latest`, marked as no longer on the PC, for free and Pro alike.

**Room.** Older versions are never cleared without asking. Asking before clearing the oldest when the drive is full comes in phase 4.

## Phase 3: Get files back

**Free for everyone.** Getting files back is never behind Pro, and the backup stays readable without the app.

**Finding backups.** Every drive the Back up screen offers is searched for `AM Backup\*\backup-details.json`, newest first. This person's backup of this PC is chosen first, so it works on another PC too, such as after the old one breaks.

**Dates.** "The newest copies" is everything in `Latest`. Each date that has older copies (Pro) is offered too: for each file, the copy that was newest just after that backup. Files deleted from the PC are listed, marked "No longer on the PC".

**Choosing files.** A search box (every word must match the folder and path) and tick boxes, with **Tick all these** for a whole folder. At most 500 files are shown at once, so a big photo library doesn't freeze the screen. Ticks are kept while searching.

**Where they go.** Back where they were (the same kind of folder on this PC, Desktop to Desktop), or all together in `Desktop\Restored files <date>`. From a backup of another PC, the new folder is the starting choice.

**Never replacing anything.** A file put back where nothing is gets its own name, so a deleted file comes back as it was. If something is already at the name, the copy gets "(restored)", then "(restored 2)" and so on. Written as `.partial`, checked against the fingerprint taken when it was backed up, and moved into place without overwriting. A copy that doesn't match isn't put back, and the reason is listed. Nothing in the backup is changed.

## Phase 4: Home screen and extras

**How up to date.** A box at the top of Back up is green (backed up in the last 7 days), amber (8 to 30 days, or the last backup didn't finish) or red (over 30 days, or never), with the drive and its free space after the last backup. It comes from `last-backup.json` in the app's own folder on this PC, so it works with the drive unplugged.

**Extras.** Outlook email files (`.pst`, not `.ost`, which Outlook makes again from online), game saves (Saved Games and Documents\My Games) and bookmarks from Edge, Chrome and Firefox, saved as bookmarks HTML files. Copied from AM New PC, without the wallpaper. Game saves inside a ticked Documents are only copied once.

**Bookmarks only change when they change.** They're saved to a fresh folder, then only files whose contents differ are swapped into `Bookmarks to back up`. Otherwise every backup would see new dates on the same bookmarks and Pro would keep a pointless older copy each time.

**Getting extras back.** Email files, game saves and bookmarks have no single folder to go back to, so they always go in a `Restored files <date>` folder on the Desktop, and the result says so.

**Full drive.** When the drive hasn't room and clearing the oldest older copies (by when they were replaced) would make enough, the screen offers it. Nothing is deleted until the person says yes in the question box, whose default is **Not now**. Only files inside `Older versions` are ever deleted, whatever the details file says, and the newest copy of every file always stays.

## Phase 5: Pro licence

The licence code is AM New PC's, which is already in use: Polar's licence key API, the key kept on the PC with Windows' own protection for the signed-in person (DPAPI), checked online every 7 days, and Pro keeps working for 30 days without an answer. **Remove this PC** gives an activation back. Keys for other AM Software apps are turned away, because the app checks the key belongs to AM Backup Pro's benefit.

**Get Pro is still hidden.** `checkoutUrl` stays empty until phase 6, when Pro does something, so nobody can buy it early. **Enter licence key** is shown so a key can be tested.

Developer mode (`AMBACKUP_DEV_PRO=1`, Debug builds only) switches Pro on without a key for testing.

## Phase 6a: Pro switched on

**Older versions are Pro.** A Pro backup, by hand or by itself, sets `KeepOlderVersions`, so the old copy of a changed file moves to `Older versions`. Free still replaces it. Getting older versions back stays free, so a backup made with Pro is never locked if the licence ends.

**Backing up by itself.** A Task Scheduler task for this Windows account (`AM Backup (<user>)`), added with `schtasks /Create /XML`, with no administrator permission. It runs only while the person is signed in, every 15 minutes, also on battery, and starts late if the PC was asleep. Each start the app, with `--automatic` and no window, checks:

- Pro is on, and backing up by itself is switched on in the settings.
- A drive that already holds this PC's backup is plugged in. It never starts a first backup on a drive, so a friend's USB stick is never filled.
- The last backup that finished on that drive is over 20 hours old (once a day) or 55 minutes (every hour).

Then it backs up the folders that were ticked last time, the same way as **Start backup**. A logon trigger was left out because Windows only lets administrators add those. "When the drive is plugged in" is met by the 15 minute check rather than a device event, because Windows' device event log is off by default.

**It never clears older copies by itself.** A full drive leaves a note on the Back up screen instead, which a good backup clears.

**The task runs a copy of the app** in `%LocalAppData%\AMSoftware\Backup\app`, so it keeps working if the download is moved or deleted. Each time the app opens, the copy is brought up to date.

**Second drive.** Every plugged-in drive holding this PC's backup is backed up by itself. Free can still back up to any drive by hand: stopping that would only get in people's way.

**Get Pro is on.** The checkout link is in `appsettings.json` now that Pro does something.

**Opening the app during a backup by itself** says so and closes, rather than two copies writing to one drive.

## Phase 6b: Network folder and password

**Network folder (Pro).** Typed as `\\NAS\Backups` or a network drive letter; a folder on this PC is turned away. Before it's added, the app checks it can be reached and writes and deletes a small file there. Windows keeps the share's sign-in (the person ticks Remember my credentials in File Explorer), so AM Backup never handles that password. A folder that doesn't answer within 5 seconds is left out of the list rather than holding up the screen. Backing up by itself includes it like any other drive. It isn't offered without Pro.

**Password (Pro): one zip per file.** Each file goes into a zip of its own, `letter.txt.zip`, locked with AES-256 in the WinZip AE-2 form (PBKDF2-SHA1, 1000 rounds, as the format sets, with an HMAC-SHA1 code on every file). Zip64 sizes are always used, so files over 4 GB work. This keeps the backup a normal folder, keeps "only copy what changed" and older versions working file by file, and means 7-Zip opens any file with the password, so a locked backup never depends on AM Backup. Checked here against 7-Zip on Linux (including a 4.4 GB file) and on every Windows build. Passwords keep to the characters on an English keyboard without £ and accents, because 7-Zip on Windows turns other characters into bytes by the PC's language settings, so they wouldn't open the same everywhere (the Windows build caught this). File and folder names aren't hidden; the screen and the read-me say so.

**Checking a copy in a locked backup** means unlocking it again from the drive and comparing its fingerprint with the original's, the same as an unlocked one.

**The password itself** is never stored on the drive. The details file holds a PBKDF2-SHA256 fingerprint (200,000 rounds) so the app can tell a wrong password before using it. If the person ticks Remember the password on this PC (on by default, and needed for backing up by itself), it's kept in `passwords.dat` encrypted with Windows' Data Protection for this Windows account only. It's never logged.

**Only a new backup can be locked.** Locking an existing one would mean copying every file again, and there's no "change password", for the same reason. To change, start a new backup on another drive. The question before the first locked backup says so, and to write the password down.

**Getting files back from a locked backup** asks for the password unless this PC remembers it. It's free, like all getting back. A backup made with Pro stays usable by hand if Pro ends.

**Free or Pro.** Locking is offered only with Pro. Version 0.7.0, because 6a was 0.6.0.

## Phase 7: Release

The release workflow is AM New PC's: pushing a `v*` tag, or publishing a release on the Releases page, tests, builds the single `AMBackup.exe`, writes `AMBackup.exe.sha256` and attaches both. The file name never changes, so the README's "latest download" link always works. Afzal publishes; the steps and the real-PC checks to do first are in [releasing.md](releasing.md), and the notes to paste are in [release-notes.md](release-notes.md).
