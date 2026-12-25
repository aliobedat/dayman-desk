namespace DaymanDesk.App;

/// <summary>Desk 3: what the setup asks of the listener (App/SpoolWatcher.cs).</summary>
sealed partial class Runtime
{
    /// <summary>From now on this PC only listens to the Windows queue (no port, no hidden queue).</summary>
    public void StartListening()
    {
        if (!Cfg.Current.Listen) Cfg.Update(c => c.Listen = true);
        StateChanged?.Invoke();
    }

    /// <summary>The last receipt for «الأرقام غير صحيحة»: the owner shows which rows hold the two numbers.</summary>
    public DaymanDesk.Core.FieldConfirmation? LastPaperToConfirm() => Agent.PendingConfirmation;

    /// <summary>Prints the last slip again the other way (raw bytes against a page drawn by the driver). False: there is no other way.</summary>
    public bool TryOtherSlip() => false;
}
