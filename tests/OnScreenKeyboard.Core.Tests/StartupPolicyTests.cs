using OnScreenKeyboard.Core.Startup;

namespace OnScreenKeyboard.Core.Tests;

/// <summary><see cref="StartupPolicy.Decide"/>: when the signed copy starts, restarts or ends.</summary>
public class StartupPolicyTests
{
    /// <summary>An administrator's normal start through the shell: the limited token, on the user's own desktop.</summary>
    private static readonly StartupFacts Normal = new()
    {
        Version = "0.2.0",
        SignedBuild = true,
        ProcessId = 4242,
        ExePath = @"C:\Program Files\OnScreenKeyboard\OnScreenKeyboard.exe",
        UserSid = "S-1-5-21-1111111111-2222222222-3333333333-1001",
        SessionId = 1,
        Desktop = @"WinSta0\Default",
        UiAccess = true,
        IntegrityLevel = 0x3000,
        Elevation = ElevationType.Limited,
    };

    private static readonly RuntimeVariable ProfilerOn = new("CORECLR_ENABLE_PROFILING", RuntimeVariableKind.Profiler, LoadsCode: true);
    private static readonly RuntimeVariable StartupHook = new("DOTNET_STARTUP_HOOKS", RuntimeVariableKind.StartupHook, LoadsCode: true);
    private static readonly RuntimeVariable DiagnosticsOff = new("DOTNET_EnableDiagnostics", RuntimeVariableKind.Diagnostics, LoadsCode: false);

    [Fact]
    public void A_normal_start_starts()
    {
        Assert.Equal(StartupVerdict.Start, StartupPolicy.Decide(Normal));
    }

    [Fact]
    public void A_standard_user_and_a_PC_without_User_Account_Control_start_too()
    {
        // A standard user's keyboard with UI access runs at medium integrity plus UI access, with a token that is not split.
        Assert.Equal(StartupVerdict.Start, StartupPolicy.Decide(Normal with { Elevation = ElevationType.Default, IntegrityLevel = 0x2010 }));
    }

    [Fact]
    public void Without_UI_access_it_still_starts()
    {
        // The keyboard then cannot type into windows that run as administrator, and says so on its toolbar.
        Assert.Equal(StartupVerdict.Start, StartupPolicy.Decide(Normal with { UiAccess = false, IntegrityLevel = 0x2000 }));
    }

    [Theory]
    [InlineData("S-1-5-18")]
    [InlineData("S-1-5-19")]
    [InlineData("S-1-5-20")]
    [InlineData("s-1-5-18")]
    public void A_service_account_ends_the_start(string sid)
    {
        Assert.Equal(StartupVerdict.EndAccount, StartupPolicy.Decide(Normal with { UserSid = sid }));
    }

    [Fact]
    public void An_account_that_could_not_be_read_ends_the_start()
    {
        Assert.Equal(StartupVerdict.EndAccount, StartupPolicy.Decide(Normal with { UserSid = null }));
    }

    [Theory]
    [InlineData(@"WinSta0\Winlogon")]
    [InlineData(@"WinSta0\Screen-saver")]
    [InlineData(@"WinSta0\SomeOtherDesktop")]
    [InlineData(@"Service-0x0-3e7$\Default")]
    [InlineData("Default")]
    [InlineData("")]
    [InlineData(null)]
    public void Any_other_desktop_ends_the_start(string? desktop)
    {
        Assert.Equal(StartupVerdict.EndDesktop, StartupPolicy.Decide(Normal with { Desktop = desktop }));
    }

    [Fact]
    public void The_user_desktop_is_matched_without_regard_to_case()
    {
        Assert.Equal(StartupVerdict.Start, StartupPolicy.Decide(Normal with { Desktop = @"winsta0\default" }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(null)]
    public void The_services_session_or_an_unknown_one_ends_the_start(int? session)
    {
        Assert.Equal(StartupVerdict.EndDesktop, StartupPolicy.Decide(Normal with { SessionId = session }));
    }

    [Fact]
    public void A_runtime_variable_that_loads_code_ends_the_start()
    {
        Assert.Equal(StartupVerdict.EndRuntimeVariable, StartupPolicy.Decide(Normal with { Variables = [DiagnosticsOff, StartupHook] }));
    }

    [Fact]
    public void Runtime_variables_that_load_nothing_do_not_stop_the_start()
    {
        RuntimeVariable profilerPathOnly = new("CORECLR_PROFILER_PATH", RuntimeVariableKind.Profiler, LoadsCode: false);

        Assert.Equal(StartupVerdict.Start, StartupPolicy.Decide(Normal with { Variables = [DiagnosticsOff, profilerPathOnly] }));
    }

    [Theory]
    [InlineData(ElevationType.Limited)]
    [InlineData(ElevationType.Default)]
    public void An_elevated_start_restarts_through_an_unelevated_Explorer(ElevationType shell)
    {
        Assert.Equal(StartupVerdict.RestartUnelevated, StartupPolicy.Decide(Normal with { Elevation = ElevationType.Full, ShellElevation = shell }));
    }

    [Theory]
    [InlineData(ElevationType.Full)]
    [InlineData(ElevationType.Unknown)]
    public void An_elevated_start_ends_when_Explorer_runs_elevated_or_not_at_all(ElevationType shell)
    {
        // Explorer would start the keyboard elevated again: over and over, if it tried.
        Assert.Equal(StartupVerdict.EndElevated, StartupPolicy.Decide(Normal with { Elevation = ElevationType.Full, ShellElevation = shell }));
    }

    [Fact]
    public void An_elevation_that_could_not_be_read_ends_the_start()
    {
        Assert.Equal(StartupVerdict.EndElevated, StartupPolicy.Decide(Normal with { Elevation = ElevationType.Unknown, ShellElevation = ElevationType.Limited }));
    }

    [Fact]
    public void The_rules_go_in_order_account_desktop_variables_elevation()
    {
        StartupFacts everythingWrong = Normal with
        {
            UserSid = "S-1-5-18",
            Desktop = @"WinSta0\Winlogon",
            Variables = [ProfilerOn],
            Elevation = ElevationType.Full,
            ShellElevation = ElevationType.Limited,
        };

        Assert.Equal(StartupVerdict.EndAccount, StartupPolicy.Decide(everythingWrong));
        Assert.Equal(StartupVerdict.EndDesktop, StartupPolicy.Decide(everythingWrong with { UserSid = Normal.UserSid }));
        Assert.Equal(StartupVerdict.EndRuntimeVariable, StartupPolicy.Decide(everythingWrong with { UserSid = Normal.UserSid, Desktop = Normal.Desktop }));
        Assert.Equal(
            StartupVerdict.RestartUnelevated,
            StartupPolicy.Decide(everythingWrong with { UserSid = Normal.UserSid, Desktop = Normal.Desktop, Variables = [] }));
    }
}
