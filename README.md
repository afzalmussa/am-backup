<p align="center">
  <img src="assets/am-logo-wide.png" alt="AM Software: fixed, set up and kept safe" width="480">
</p>

# AM Backup

AM Backup keeps a copy of your files on a USB drive or external hard drive. The first backup copies everything. After that, only new and changed files are copied, and every copy is checked against the original. Files you delete from the PC stay in the backup, so a mistake on the PC never empties it. Nothing on your PC is ever changed or deleted.

It's made by [AM Software](https://www.amsoftware.uk), a small computer repair business.

**[Download AMBackup.exe](https://github.com/afzalmussa/am-backup/releases/latest/download/AMBackup.exe)**, the latest version. There's nothing to install. Each release also has `AMBackup.exe.sha256`, its fingerprint, to check the download.

## What it does

- **Backs up your folders.** Desktop, Documents, Pictures, Music, Videos and Downloads, plus Outlook email files, game saves and your Edge, Chrome and Firefox bookmarks.
- **Only copies what changed.** After the first backup, files that haven't changed are left as they are, so later backups are quick.
- **Checks every copy.** Each copy is read back from the drive and compared with the original before it counts. Anything that couldn't be copied is listed with the reason.
- **Keeps deleted files.** A file deleted from the PC stays in the backup.
- **Says when you last backed up.** A green, amber or red box at the top says how up to date your backup is, even with the drive unplugged. When the drive is full, it offers to clear the oldest older copies, and only does so if you say yes.
- **Gets files back.** Find a file by name, tick it, and put it back where it was or in a new folder on the Desktop. A file already on the PC is never replaced: the copy from the backup gets "(restored)" added to its name. Getting files back is always free.
- **Stays a normal folder.** Your files are in `AM Backup\<your PC>\Latest` on the drive, in the same folders as on the PC. You can open them on any PC, with or without the app.

## Free and Pro

Backing up, getting files back and the reminder are free for good. The free version keeps the newest copy of each file.

AM Backup Pro is a one-off payment of £29.99 for up to 3 PCs, with no subscription. With Pro:

- **It backs up by itself.** Once a day, or every hour, whenever a drive with this PC's backup is plugged in. It uses a task in Windows' Task Scheduler for your account only, so it never needs administrator permission, and it shows no window. If it couldn't back up, for example because the drive is full, the Back up screen says so next time you open it.
- **It keeps older versions.** When a file changes, the old copy moves to `Older versions`, in a folder named after the date it was replaced, so you can get back an earlier version on **Get files back**.
- **It backs up to every drive that has this PC's backup.** Keep a second drive somewhere else and it's kept up to date too.
- **It backs up to a network folder.** A shared folder on another computer or a NAS, such as `\\NAS\Backups`. Windows keeps the folder's password; AM Backup never asks for it.
- **It can lock a backup with a password.** Each file is kept in a zip file locked with AES-256, so someone who finds the drive can't open your files. File and folder names can still be seen. Get files back in AM Backup, or open any file with [7-Zip](https://www.7-zip.org) and the password. If the password is forgotten, nobody can get the files back, AM Software included.

Click **Get Pro** to buy it, then click **Enter licence key** at the top of the window to switch it on, or to remove a PC you no longer use. Checking a licence sends only the key, AM Software's account number at Polar and a random label for the PC to Polar, who sell it.

## Is it safe to use?

- It only reads from your PC. Nothing on it is changed, moved or deleted.
- A good copy in the backup is only replaced once the new copy has been checked.
- It checks the drive has room before it starts, and tells you if a file is too big for how the drive is set up.
- It never asks for administrator permission, so it always backs up the files of the person using the PC.
- It never reads, copies or asks for passwords.
- Everything it does goes in a log you can open with **View log**. The logs are kept in `%LocalAppData%\AMSoftware\Backup\logs`.

## Using it

1. Plug in a USB drive or external hard drive.
2. Open `AMBackup.exe`. There's nothing to install.
3. Untick any folders you don't want, choose the drive, and click **Start backup**.
4. When it says your backup is up to date, you can unplug the drive.

Next time, plug in the same drive and click **Start backup** again. Only the changes are copied.

### The warning you'll see when you open it

**"Windows protected your PC".** Windows SmartScreen shows this for programs it hasn't seen many people use yet, especially ones without a code-signing certificate, which AM Backup doesn't have yet. Click **More info**, check the file is called `AMBackup.exe`, then click **Run anyway**.

## System requirements

Windows 10 or Windows 11, 64-bit.

## For developers

- `src/AMBackup.Core`: backing up, checking, the details file, wording rules and logging. Targets plain `net10.0`, so it builds and tests on Linux.
- `src/AMBackup.Windows`: the Windows versions of the Core interfaces (folders, drives, network folders, Task Scheduler, the licence and remembered passwords).
- `src/AMBackup`: the WPF app.
- `tests/AMBackup.Tests`: Core and repository tests, any OS. `tests/AMBackup.UI.Tests`: view models and window smoke tests, Windows only.

```
dotnet test AMBackup.sln
dotnet publish src/AMBackup -c Release -o publish
```

Start with `--dry-run` to see what a backup would do without writing anything to the drive.

Design decisions are in [docs/design.md](docs/design.md). How to try each version by hand is in [TESTING.md](TESTING.md). How to publish a release is in [docs/releasing.md](docs/releasing.md).

## Licence

[PolyForm Noncommercial 1.0.0](LICENSE), plus permission for anyone, businesses included, to run unmodified official releases. Third-party parts are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
