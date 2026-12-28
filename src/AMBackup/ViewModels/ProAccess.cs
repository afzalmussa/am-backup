using AMBackup.Core.Configuration;
using AMBackup.Core.Licensing;
using AMBackup.Core.Logging;
using AMBackup.Core.Platform;

namespace AMBackup.ViewModels;

/// <summary>Whether Pro is on, for the screens that have Pro parts. Behind an interface so they can be tested.</summary>
public interface IProAccess
{
    bool IsPro { get; }

    /// <summary>True when Pro is off and there's a checkout page to send the person to.</summary>
    bool CanGetPro { get; }

    void GetPro();

    event Action? Changed;
}

public sealed class LicenceProAccess : IProAccess
{
    private readonly LicenceManager licence;
    private readonly AppSettings settings;
    private readonly IShell shell;
    private readonly IAppLog log;

    // The licence can change on a background check, but the screen must be updated on its own thread.
    private readonly SynchronizationContext? _screen = SynchronizationContext.Current;

    public LicenceProAccess(LicenceManager licence, AppSettings settings, IShell shell, IAppLog log)
    {
        this.licence = licence;
        this.settings = settings;
        this.shell = shell;
        this.log = log;
        licence.Changed += () =>
        {
            if (_screen is null)
            {
                Changed?.Invoke();
            }
            else
            {
                _screen.Post(_ => Changed?.Invoke(), null);
            }
        };
    }

    public bool IsPro => licence.Current.IsPro;

    public bool CanGetPro => !IsPro && settings.HasCheckoutUrl;

    public void GetPro()
    {
        if (settings.HasCheckoutUrl)
        {
            log.Info("The person opened the Pro checkout page.");
            shell.OpenWebsite(settings.CheckoutUrl!.Trim());
        }
    }

    public event Action? Changed;
}
