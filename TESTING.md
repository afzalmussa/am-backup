# Trying AM Backup by hand

The automated tests run on every push. These are the checks worth doing yourself on a real PC.

Get the latest build from the **Actions** tab: open the newest "Build and test" run and download **AMBackup-exe** from the bottom of its Summary page.

## Version 0.1 (phase 1): First backup

You need a USB drive with some free space. A small one is fine if you untick the bigger folders.

1. **Opens without asking for administrator permission.** Double-click `AMBackup.exe`. You may see the blue SmartScreen box (More info, Run anyway). You shouldn't see the "allow this app to make changes" box.
2. **Folders.** Desktop, Documents, Pictures, Music, Videos and Downloads are listed, all ticked, with a file count and size each. Any in OneDrive have a note. If your Desktop has program shortcuts, the note says they're left out.
3. **Drives.** Your USB drive is listed with its free space, and under it: "This PC hasn't been backed up to this drive yet." Unplug it and click **Look again**: it disappears and a yellow note appears. Plug it back in and click **Look again**.
4. **Space.** Tick folders until the total is bigger than the drive's free space. The text under step 3 turns amber and **Start backup** greys out.
5. **Start.** With something that fits, click **Start backup**. The question box's highlighted button is **Not now**. Click **Start backup** in the box.
6. **While it runs.** The bar fills, and it says which file it's on. Try closing the window: it asks first, with **Keep going** highlighted.
7. **Finished.** It says your backup is up to date. Click **Open the backup**: File Explorer opens `AM Backup\<PC name> (<your name>)\Latest` with your folders inside it. One level up are `About this backup.txt` and `backup-details.json`.
8. **Nothing on the PC changed.** Check a few files on your Desktop still have their old dates.
9. **Only changes next time.** Change a text file on your Desktop and add a new one. Click **Back up again**. Step 2 now says when you last backed up, and step 3 says 1 new file and 1 changed file will be copied, and how many haven't changed. Start it. Only those two are copied, and the changed file in `Latest` has your new words.
10. **Nothing changed.** Back up again straight away. It says nothing has changed, and finishes at once.
11. **Deleted files stay.** Delete a test file from your Desktop and back up again. Step 3 says 1 file no longer on this PC stays in the backup. It's still in `Latest`.
12. **A file in use.** Open a document in Word and back up Documents. If Word has the file locked it's listed under "Not in the backup" with the reason. Everything else is copied.
13. **Stop.** Start a big first backup to an empty drive and click **Stop**. It says it was stopped, and the backup folder has `The last backup didn't finish.txt`. Start again: it carries on with the files not yet copied, and the note goes once it finishes.
14. **Unplug part way.** Start a big backup and pull the drive out. It says the drive filled up or was unplugged. Plug it back in and back up again: it carries on.
15. **Copy of the app.** The drive has `AM Backup\AMBackup.exe`.
16. **Log.** Click **View log**. Every step above is there.

A FAT32 drive (many older or smaller USB sticks) can't hold files of 4 GB or more. If you have a big video, AM Backup says before starting that it'll be left out.

## Version 0.2 (phase 2): Older versions

Older versions are Pro, and Pro arrives in version 0.5, so there's nothing new to see by hand in this version. The automated tests cover it. The hand checks are in version 0.6.

## Version 0.3 (phase 3): Get files back

Use the drive from the version 0.1 checks.

1. **Finds the backup.** Open **Get files back**. Your backup is chosen, with your name, the PC, the drive and when it was last backed up.
2. **No backup.** Unplug the drive and click **Look again**. A yellow note says no backups can be found. Plug it back in and click **Look again**.
3. **Files.** The date says "The newest copies" and your files are listed with their folder, size and date. Type part of a folder name: only matching files show. Click **Tick all these**, clear the search, and the ticked count stays.
4. **A deleted file comes back.** Delete a test file from your Desktop, back up, then find it here. It says "No longer on the PC". Tick it, leave **Back where they were**, click **Get them back** and say yes. It's back on your Desktop under its own name with its old date.
5. **Never replaces.** Tick a file that's still on your Desktop and get it back. The original is untouched, and next to it is `name (restored).ext`.
6. **New folder.** Choose **In a new folder on the Desktop** and get a few files back. A `Restored files <date>` folder appears on your Desktop with them inside. **Open the folder** opens it.
7. **Another PC.** Plug the drive into another PC (or sign in as another Windows account) and open `AM Backup\AMBackup.exe` from it. Get files back lists the backup and starts with **In a new folder on the Desktop**.
8. **The backup is unchanged.** Check `backup-details.json` on the drive has the same date as before.

## Version 0.4 (phase 4): Home screen and extras

1. **Red before the first backup.** On a PC that hasn't used AM Backup, the box at the top of Back up is red and says "Not backed up yet".
2. **Green after.** Back up. The box turns green: "Last backed up today at ..." with the drive's free space. Unplug the drive and close and open the app: it still says so.
3. **Extras.** If the PC has Outlook `.pst` files, game saves or browser bookmarks, they're listed after Downloads with a note on each. Close Outlook before backing up email.
4. **Bookmarks aren't copied again.** Back up twice without changing any bookmarks. The second time, bookmarks aren't among the changed files.
5. **Extras come back to a new folder.** On Get files back, tick a bookmarks file and a document, leave **Back where they were**, and get them back. The document goes back beside the original; the bookmarks go in `Restored files <date>` on the Desktop, and the result says why.
6. **Full drive.** Needs older copies, so check this with Pro in version 0.6.

## Version 0.5 (phase 5): Pro licence

Needs a real AM Backup Pro key from Polar.

1. The top of the window says **Free version** and there's no **Get Pro** button yet.
2. Click **Enter licence key**, paste the key and click the button to switch it on. It says Pro is on, shows "Used on 1 of 3 PCs" and the top says **Pro**.
3. Close and open the app: still **Pro**.
4. Try a key from AM New PC or AM Update. It says it's for a different product.
5. Click **Remove this PC**. It goes back to **Free version** and Polar shows the activation gone.

## Version 0.6 (phase 6a): Pro switched on

Needs Pro (a real key, or a Debug build with `AMBACKUP_DEV_PRO=1`).

1. **Get Pro.** On the free version, **Get Pro** at the top and in the "Back up by itself" box opens the AM Backup Pro checkout page.
2. **Older versions.** With Pro, back up, change a file, back up again. The old copy is in `Older versions\<date>\Desktop\...` and **Get files back** lists the earlier date.
3. **Switch on.** Click **Switch on** under "Back up by itself". Task Scheduler (open it from Start) shows `AM Backup (<you>)` in the Task Scheduler Library, running every 15 minutes, with "Run only when user is logged on". No administrator prompt appeared.
4. **It backs up by itself.** Choose **Every hour**, change a file, unplug and plug in the drive, and wait up to 15 minutes. The log shows "Automatic backup ... started", no window opened, and the status box says backed up today.
5. **After a restart.** Restart the PC, sign in, plug in the drive, and wait. It backs up again once due.
6. **Not a new drive.** Plug in a USB stick with no AM Backup folder. Nothing is written to it.
7. **Full drive.** With a nearly full drive, the next time you open AM Backup an amber box says the automatic backup didn't run and why.
8. **Opening during a run.** Open AM Backup while it's backing up by itself: it says it's backing up and to try again in a few minutes.
9. **On battery.** On a laptop, unplug the charger: it still runs.
10. **Switch off.** Click **Switch off**. The task is gone from Task Scheduler.

## Version 0.7 (phase 6b): Network folder and password

Needs Pro.

1. **Network folder.** In File Explorer, open a shared folder on a NAS or another PC and tick Remember my credentials. In AM Backup, type its address under "Back up to a network folder" and click **Add**. It's chosen in the list as "Backups on NAS". Back up: the files are in `\\NAS\Backups\AM Backup\<PC> (<you>)\Latest`.
2. **Wrong address.** Type `C:\Users`: it says that isn't a network folder. Type a NAS that's switched off: it says it can't reach it, within a few seconds.
3. **Network folder by itself.** With backing up by itself on, the network folder is backed up when due, the same as a USB drive.
4. **Lock a new backup.** On a drive with no backup of this PC, tick **Lock this backup with a password**, type a password twice, and back up. It asks you to write it down first. Each file on the drive is now `name.zip`.
5. **Open with 7-Zip.** On any PC with 7-Zip, open one of those zips and type the password: the file opens. A wrong password doesn't.
6. **Get files back.** On another PC, open AM Backup from the drive, choose the backup, tick files and type the password. Wrong password: it says so and nothing is copied. Right password: the files come back.
7. **Remembered.** On the first PC, the next backup doesn't ask for the password, and backing up by itself carries on with the locked backup.
8. **Big file.** Back up a file over 4 GB to a locked backup, then get it back. It matches.

## Version 1.0 (phase 7): Release

The release itself is checked in [docs/releasing.md](docs/releasing.md). Before the first one, do the real-PC checks listed at the top of that page, then:

1. **The release download.** After publishing, download `AMBackup.exe` with the README's link and check `Get-FileHash AMBackup.exe` matches `AMBackup.exe.sha256`.
2. **Version.** The bottom of the window says Version 1.0.0.
3. **The copy on the drive.** After a backup, `AM Backup\AMBackup.exe` on the drive opens, and Get files back works from it.
