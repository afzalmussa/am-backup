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
