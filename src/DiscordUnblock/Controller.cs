namespace DiscordUnblock;

public static class Controller
{
    public static void StopAll()
    {
        try { ZapretEngine.Disable(); } catch (Exception ex) { Log.Write("zapret: " + ex.Message); }
        try { AwgEngine.Disable(); } catch (Exception ex) { Log.Write("AmneziaWG: " + ex.Message); }
    }

    public static void EnableZapret(Profile p, Strategy s)
    {
        try { AwgEngine.Disable(); } catch (Exception ex) { Log.Write("AmneziaWG: " + ex.Message); }
        ZapretEngine.Enable(p, s);
        new State { Mode = "zapret", StrategyId = s.Id }.Save();
    }

    public static void EnableAwg(Profile p)
    {
        ZapretEngine.Disable();
        AwgEngine.Enable(p);
        var st = State.Load();
        st.Mode = "awg";
        st.Save();
    }

    /// <summary>Восстановить режим из state.json (после обновления программы / смены профиля).</summary>
    public static void Restore()
    {
        var st = State.Load();
        var p = Profile.LoadCurrent();
        switch (st.Mode)
        {
            case "zapret":
                var s = p.FindStrategy(st.StrategyId) ?? p.Strategies![0];
                EnableZapret(p, s);
                break;
            case "awg":
                EnableAwg(p);
                break;
        }
    }

    public static void StopWinDivert()
    {
        try { ServiceManager.Stop("WinDivert", 3000); } catch { }
    }
}
