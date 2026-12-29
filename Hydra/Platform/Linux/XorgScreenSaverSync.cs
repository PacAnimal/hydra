using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace Hydra.Platform.Linux;

public sealed class XorgScreenSaverSync : PollingScreenSaverSync
{
    private readonly nint _display;
    private readonly nint _rootWindow;
    private readonly bool _hasSs;    // XScreenSaver extension available
    private readonly bool _hasDpms;  // DPMS available and functional
    private readonly nint _ssInfo;   // heap-allocated XScreenSaverInfo*

    private readonly ILogger<XorgScreenSaverSync> _log;
    private readonly Relay.IntervalGate _wakeLog = new(TimeSpan.FromSeconds(30));

    public XorgScreenSaverSync(ILogger<XorgScreenSaverSync> log) : base(log)
    {
        _log = log;
        _display = XlibRuntime.OpenDisplay();
        if (_display == nint.Zero) return;

        _rootWindow = NativeMethods.XDefaultRootWindow(_display);
        try
        {
            _hasSs = NativeMethods.XScreenSaverQueryExtension(_display, out _, out _);
        }
        catch (DllNotFoundException e)
        {
            if (log.IsEnabled(LogLevel.Warning)) log.LogWarning("libXss not loadable; screensaver sync disabled: {Message}", e.Message);
        }
        _hasDpms = NativeMethods.DPMSQueryExtension(_display, out _, out _) && NativeMethods.DPMSCapable(_display);

        if (_hasSs)
            _ssInfo = NativeMethods.XScreenSaverAllocInfo();

        if (_hasDpms)
            _hasDpms = ProbeDpmsForceLevel();

        if (_hasDpms)
            log.LogInformation("DPMS available");
        else
            log.LogInformation("DPMS not available — display power control disabled");
    }

    public override void Activate()
    {
        if (_display == nint.Zero) return;
        _ = NativeMethods.XForceScreenSaver(_display, NativeMethods.ScreenSaverActive);
        if (_hasDpms) _ = NativeMethods.DPMSForceLevel(_display, NativeMethods.DPMSModeStandby);
        _ = NativeMethods.XFlush(_display);
    }

    public override void Deactivate()
    {
        if (_display == nint.Zero) return;
        _ = NativeMethods.XForceScreenSaver(_display, NativeMethods.ScreenSaverReset);
        if (_hasDpms) _ = NativeMethods.DPMSForceLevel(_display, NativeMethods.DPMSModeOn);
        _ = NativeMethods.XFlush(_display);
    }

    public override void ResetIdleTimer()
    {
        if (_display == nint.Zero) return;
        _ = NativeMethods.XResetScreenSaver(_display);
        if (_hasDpms) _ = NativeMethods.DPMSForceLevel(_display, NativeMethods.DPMSModeOn);
        _ = NativeMethods.XFlush(_display);
    }

    // an X server powers DPMS back on for XTest input, but not every driver does, and a blanked screensaver needs the reset
    public override void WakeDisplayIfAsleep()
    {
        if (_display == nint.Zero || !(IsScreensaverOn() || IsDpmsOff())) return;
        if (_wakeLog.TryEnter()) _log.LogInformation("Display asleep under remote input — waking it");
        WakeDisplay();
    }

    protected override bool IsScreensaverOn()
    {
        if (_hasSs && _ssInfo != nint.Zero)
        {
            var result = NativeMethods.XScreenSaverQueryInfo(_display, _rootWindow, _ssInfo);
            if (result != 0)
            {
                // XScreenSaverInfo.state is the first int after the Window field (offset 8 on 64-bit)
                var state = Marshal.ReadInt32(_ssInfo, 8);
                return state == NativeMethods.ScreenSaverOn;
            }
        }

        if (_hasDpms)
        {
            NativeMethods.DPMSInfo(_display, out var level, out _);
            return level != NativeMethods.DPMSModeOn;
        }

        return false;
    }

    // with the screensaver off (xset s off) DPMS can still turn the monitor off, which IsScreensaverOn does not see
    private bool IsDpmsOff()
    {
        if (!_hasDpms) return false;
        NativeMethods.DPMSInfo(_display, out var level, out _);
        return level != NativeMethods.DPMSModeOn;
    }

    // Probes DPMSForceLevel to detect servers that report DPMS as capable/enabled but fail ForceLevel
    // with BadMatch (e.g. DPMS disabled via xset -dpms).
    private bool ProbeDpmsForceLevel() =>
        XErrors.Succeeds(_display, () => _ = NativeMethods.DPMSForceLevel(_display, NativeMethods.DPMSModeOn));

    protected override Task OnShutdown(CancellationToken cancel)
    {
        if (_ssInfo != nint.Zero) _ = NativeMethods.XFree(_ssInfo);
        if (_display != nint.Zero) _ = NativeMethods.XCloseDisplay(_display);
        return Task.CompletedTask;
    }
}
