# Releasing AM Backup

How to publish a new version. The release workflow does the building, so a release is mostly checking.

## Do these first: not yet tried on real PCs

These have only been tested by the automated tests so far. Do them before the first release, and again after any change to them.

1. **A real AM Backup Pro key.** Make a key in Polar with a 100% discount code on the AM Backup Pro product (never a real card), then disable the code. Enter the key on a test PC: the header changes to "Pro". Click **Remove this PC**: it goes back to "Free version" and the activation disappears in Polar. Also check **Get Pro** opens the right checkout page, showing £29.99. ([TESTING.md](../TESTING.md), versions 0.5 and 0.6.)
2. **Unplugging part way.** Start a big first backup and pull the drive out. The app says the drive stopped working; plug it back in and back up again, and it carries on. ([TESTING.md](../TESTING.md), version 0.1.)
3. **Getting files back on a second PC.** Plug the drive into another PC, open `AMBackup.exe` from the drive, and get a few files back into a new folder on the Desktop. ([TESTING.md](../TESTING.md), version 0.3.)
4. **Backing up by itself after a restart.** With Pro, switch it on, restart the PC, sign in and plug in the drive. Within 15 minutes it backs up with no window, also on a laptop on battery. ([TESTING.md](../TESTING.md), version 0.6.)
5. **A network folder.** Add a NAS or shared folder, back up to it by hand and by itself. ([TESTING.md](../TESTING.md), version 0.7.)
6. **A locked backup.** Lock a new backup with a password, open one of its files with 7-Zip, and get files back on another PC with the password. ([TESTING.md](../TESTING.md), version 0.7.)

Write down anything that looked wrong, and fix it on `main` before releasing.

## Before you release

1. Make sure `main` has everything you want in the release, and the latest **Build and test** run on `main` is green on the [Actions page](https://github.com/afzalmussa/am-backup/actions).
2. Download **AMBackup-exe** from that run and work through [TESTING.md](../TESTING.md) on a spare PC or virtual machine. For a small fix, the sections it touches are enough. For the first release, do all of it.
3. Check the shipped settings in `src/AMBackup.Core/Configuration/appsettings.json`: the Polar organisation id, the AM Backup Pro benefit id (`2fee1b87-79b0-4f13-8054-036772d56582`) and the checkout link. `sandbox` must be `false`. The tests check all of this too.
4. In Polar, check the AM Backup Pro benefit has **Limit Activations** on and set to 3.
5. Copy the notes for this version from [release-notes.md](release-notes.md), ready to paste.

## Choosing the version number

Versions look like `1.0.0`: the first number for big changes, the second for new features, the last for fixes. A version with a dash, like `1.1.0-beta.1`, is published as a pre-release, which the "latest download" link skips.

You don't need to change any file to set the version. The workflow takes it from the tag and builds it into the app, where it shows in the window and in the log.

## Publishing

On GitHub, open **Releases**, then **Draft a new release**. Type `v1.0.0` in **Choose a tag** and pick **Create new tag on publish**, keep the target as `main`, paste the notes, and click **Publish release** (not **Save draft**: a draft doesn't create the tag).

Or from a terminal in the repository, on an up-to-date `main`:

```
git tag v1.0.0
git push origin v1.0.0
```

Either way the **Release** workflow:

1. checks the tag looks like `v1.2.3` or `v1.2.3-beta.1`,
2. runs every test,
3. builds the single-file `AMBackup.exe`,
4. writes `AMBackup.exe.sha256` with its fingerprint,
5. attaches both files to the release. A release made on the Releases page keeps its notes; one made by pushing a tag gets notes generated from the merged pull requests.

A release made on the Releases page has no files for the few minutes the workflow takes, so the download link only works once the run on the [Actions page](https://github.com/afzalmussa/am-backup/actions) has finished.

The file is always called `AMBackup.exe`, so [the download link](https://github.com/afzalmussa/am-backup/releases/latest/download/AMBackup.exe) in the README always gets the newest release.

## After it's published

1. Open the release page and check both files are there.
2. Download `AMBackup.exe` with the README's download link, run `Get-FileHash AMBackup.exe` in PowerShell and check it matches the `.sha256` file.
3. Open it on a clean PC. Windows SmartScreen will show "Windows protected your PC" until the app is code-signed or enough people have run it. That's expected, and the README explains it.

## If something goes wrong

- **The release has no files.** Check the [Actions page](https://github.com/afzalmussa/am-backup/actions) for a **Release** run. If there isn't one, GitHub didn't start it (this can happen with a release first saved as a draft). Open **Release** on the left, click **Run workflow**, type the release's tag (for example `v1.0.0`) and click the green **Run workflow** button. It builds that tag and adds the files, keeping the notes.
- **The workflow failed.** Nothing is published. Open the run, fix the problem on `main`, delete the tag (on the Releases page, or `git push origin :refs/tags/v1.0.0` and `git tag -d v1.0.0`) and tag again.
- **A bad release went out.** Don't change it in place. Fix it on `main` and release the next fix version, for example `v1.0.1`. If it's serious, mark the bad release as a pre-release so the download link goes back to the one before.

## Code signing

The app isn't code-signed yet. When there's a certificate, signing goes in the release workflow after **Publish single-file app** and before the checksum is written, so the checksum matches the signed file.
