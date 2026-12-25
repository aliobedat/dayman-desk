using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>Desk 3: what the setup asks of the listener (Runtime.Listen.cs, SpoolWatcher.cs).</summary>
sealed partial class Runtime
{
    /// <summary>The setup installed the program and paired it: from now on this PC's print queues are read.</summary>
    public void ListenFromSetup()
    {
        MigrateToken();
        if (!Cfg.Current.Listen) Cfg.Update(c => c.Listen = true);
        StartListening();
        Agent.ClearProblem(Problems.ForwardFailed, Problems.ListenerBusy, Problems.RestoreFailed, Problems.UpdateInstallFailed);
        StateChanged?.Invoke();
    }

    /// <summary>The last slip sent to a printer, for «لا، لم تخرج».</summary>
    volatile Tuple<string, Slip>? _lastSlip;

    /// <summary>The check slip, on the way every slip of this printer goes.</summary>
    public bool PrintCheck(string printer, Slip slip)
    {
        _lastSlip = Tuple.Create(printer, slip);
        try { return Queues.PrintAlone(printer, slip); }
        catch (Exception ex) { Log.Error("slip: the check slip failed: " + ex.Message); return false; }
    }

    /// <summary>Neither way gave a paper: the usual one again.</summary>
    public void UsualSlip()
    {
        if (_lastSlip is { } last) Cfg.Update(c => c.SlipWay.Remove(last.Item1));
    }

    /// <summary>
    /// The owner saw no paper with the QR: the last slip is printed again the other way (the printer's own bytes against a
    /// page drawn by its driver), and that printer keeps this way. False: no slip was sent yet, or the printer refused it.
    /// </summary>
    public bool TryOtherSlip()
    {
        if (_lastSlip is not { } last) return false;
        try { return Queues.PrintOtherWay(last.Item1, last.Item2); }
        catch (Exception ex) { Log.Error("slip: the other way failed: " + ex.Message); return false; }
    }
}
