namespace AMBackup.Core.Locking;

/// <summary>Wording for locking a backup with a password.</summary>
public static class LockText
{
    public const string Offer = "Lock this backup with a password (Pro)";

    public const string OfferDetail =
        "Each file is kept in a zip file locked with the password, so someone who finds the drive can't open your files. File and folder names can still be seen. " +
        "If the password is forgotten, the files can't be got back by anyone, AM Software included.";

    public const string LockedNote = "This backup is locked with a password. Type it to back up.";

    public const string Remember = "Remember the password on this PC, so it isn't asked for each time and backups by themselves can run";

    public const string TooShort = "Choose a password of at least 8 letters, numbers or spaces. A few words together are easy to remember and hard to guess.";

    public const string NotPlain =
        "Leave out £ and letters with accents, such as é, so the files open with 7-Zip on any PC. Letters, numbers, spaces and the other keyboard symbols are all fine.";

    public const string DoNotMatch = "The two passwords aren't the same. Type the same password in both boxes.";

    public const string WrongPassword = "That isn't the password this backup was locked with. Check Caps Lock is off and try again.";

    public const string ConfirmHeading = "Lock this backup with a password?";

    public const string ConfirmBody =
        "Write the password down and keep it somewhere safe, away from the drive. Without it, nobody can get these files back, AM Software included. " +
        "A backup can't be unlocked later or given a new password: to change it, start a new backup on another drive.";

    public const string ConfirmYes = "Lock it with this password";
}
