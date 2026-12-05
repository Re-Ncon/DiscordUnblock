using System.Diagnostics;

namespace DiscordUnblock;

public sealed class MainForm : Form
{
    private Profile _profile;

    private readonly Label _status = new() { AutoSize = true, Font = new Font("Segoe UI", 11f, FontStyle.Bold), Margin = new Padding(3, 3, 3, 6) };
    private readonly ComboBox _strategy = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
    private readonly Button _zOn = Btn("Включить");
    private readonly Button _auto = Btn("Автоподбор");
    private readonly Button _dry = Btn("Проверить параметры");
    private readonly Label _awgInfo = new() { AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
    private readonly Button _awgLoad = Btn("Загрузить .conf");
    private readonly Button _awgOn = Btn("Включить VPN");
    private readonly Button _off = Btn("Выключить всё");
    private readonly Button _check = Btn("Проверить доступ");
    private readonly Button _import = Btn("Импорт конфига…");
    private readonly Button _export = Btn("Экспорт конфига…");
    private readonly Button _reset = Btn("Сбросить конфиг");
    private readonly Button _folder = Btn("Папка данных");
    private readonly Button _logs = Btn("Выгрузить логи");
    private readonly Label _profileInfo = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 6, 3, 3) };
    private readonly TextBox _log = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
        Font = new Font("Consolas", 9f), BackColor = SystemColors.Window, WordWrap = true,
    };

    private CancellationTokenSource? _autoCts;
    private bool _busy;

    private static Button Btn(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(6, 2, 6, 2) };

    public MainForm()
    {
        Text = $"Discord + YouTube Unblock {Application.ProductVersion.Split('+')[0]}";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(720, 600);
        Size = new Size(780, 680);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f);

        _profile = Profile.LoadCurrent();

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(10) };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        root.Controls.Add(_status);

        var gz = Group("1. Обход DPI (zapret) — затрагивает только Discord и YouTube, остальной трафик не трогается");
        var fz = Flow();
        fz.Controls.AddRange(new Control[] { _strategy, _zOn, _auto, _dry });
        gz.Controls.Add(fz);
        root.Controls.Add(gz);

        var ga = Group("2. Если обход DPI не помогает — VPN AmneziaWG только для Discord и YouTube (нужен свой .conf)");
        var fa = Flow();
        fa.Controls.AddRange(new Control[] { _awgLoad, _awgOn, _awgInfo });
        ga.Controls.Add(fa);
        root.Controls.Add(ga);

        var fb = Flow();
        fb.Controls.AddRange(new Control[] { _off, _check, _import, _export, _reset, _folder, _logs, _profileInfo });
        root.Controls.Add(fb);

        root.Controls.Add(_log);
        Controls.Add(root);

        _zOn.Click += async (_, _) => await OnZapretOn();
        _auto.Click += async (_, _) => await OnAuto();
        _dry.Click += async (_, _) => await OnDryRun();
        _awgLoad.Click += async (_, _) => await OnAwgLoad();
        _awgOn.Click += async (_, _) => await OnAwgOn();
        _off.Click += async (_, _) => await Busy(() => { Controller.StopAll(); new State().Save(); });
        _check.Click += async (_, _) => await OnCheck();
        _import.Click += async (_, _) => await OnImport();
        _export.Click += (_, _) => OnExport();
        _reset.Click += async (_, _) => await OnReset();
        _logs.Click += async (_, _) => await OnExportLogs();
        _folder.Click += (_, _) => { Directory.CreateDirectory(Paths.DataDir); Process.Start("explorer.exe", Paths.DataDir); };

        Log.Line += OnLogLine;
        FormClosed += (_, _) => { Log.Line -= OnLogLine; _autoCts?.Cancel(); };

        FillStrategies();
        RefreshStatus();
        Shown += (_, _) => Startup();
    }

    private static GroupBox Group(string text) => new()
    {
        Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top,
        Padding = new Padding(8, 6, 8, 6), Margin = new Padding(0, 4, 0, 4),
    };

    private static FlowLayoutPanel Flow() => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, WrapContents = true,
    };

    private void OnLogLine(string line)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(() => OnLogLine(line)); return; }
        _log.AppendText(line + Environment.NewLine);
    }

    private void Startup()
    {
        if (!ZapretEngine.EngineAvailable)
            Log.Write($"ВНИМАНИЕ: нет {Paths.Winws}. Вероятно, его удалил антивирус. " +
                      "Добавьте папку программы в исключения и переустановите.");
        foreach (var c in ZapretEngine.FindConflicts())
            Log.Write($"ВНИМАНИЕ: запущен {c}. Он конфликтует с этой программой — закройте/удалите его.");
        foreach (var v in OtherVpn.Active())
            Log.Write($"ВНИМАНИЕ: включён другой VPN: {v}. Выключите его на время проверки — иначе результаты недостоверны, а голос может не работать.");
        if (State.Load().Mode == "off")
            Log.Write("Обход выключен. Нажмите «Автоподбор» — программа сама найдёт рабочий способ.");
    }

    private void FillStrategies()
    {
        _strategy.Items.Clear();
        foreach (var s in _profile.Strategies!) _strategy.Items.Add(s);
        var st = State.Load();
        var cur = _profile.FindStrategy(st.StrategyId);
        _strategy.SelectedItem = cur ?? _profile.Strategies![0];
        _profileInfo.Text = $"Конфиг: {_profile.Name ?? "?"} v{_profile.Version}, стратегий: {_profile.Strategies!.Count}" +
                            (File.Exists(Paths.ProfileFile) ? " (загружен)" : " (встроенный)");
    }

    private void RefreshStatus()
    {
        var z = ZapretEngine.IsRunning;
        var a = AwgEngine.IsRunning;
        var st = State.Load();
        if (z)
        {
            var s = _profile.FindStrategy(st.StrategyId);
            _status.Text = $"● Работает: обход DPI ({s?.Name ?? st.StrategyId})";
            _status.ForeColor = Color.ForestGreen;
        }
        else if (a)
        {
            _status.Text = "● Работает: VPN AmneziaWG (только Discord и YouTube)";
            _status.ForeColor = Color.ForestGreen;
        }
        else if (st.Mode != "off")
        {
            _status.Text = "● Включено в настройках, но служба не работает — нажмите «Включить» ещё раз";
            _status.ForeColor = Color.DarkOrange;
        }
        else
        {
            _status.Text = "○ Выключено";
            _status.ForeColor = Color.Gray;
        }

        var exe = AwgEngine.FindExe();
        _awgInfo.Text = (AwgEngine.HasConf ? "Конфиг загружен" : "Конфиг не загружен") +
                        (exe == null ? " · AmneziaWG не установлен" : "");
        _awgOn.Enabled = !_busy && AwgEngine.HasConf && exe != null;
    }

    private void SetBusy(bool busy, bool autoMode = false)
    {
        _busy = busy;
        foreach (var b in new[] { _zOn, _dry, _awgLoad, _awgOn, _off, _check, _import, _reset, _logs })
            b.Enabled = !busy;
        _strategy.Enabled = !busy;
        _auto.Enabled = !busy || autoMode;
        _auto.Text = busy && autoMode ? "Стоп" : "Автоподбор";
        UseWaitCursor = busy && !autoMode;
        if (!busy) RefreshStatus();
    }

    private async Task Busy(Action work)
    {
        if (_busy) return;
        SetBusy(true);
        try { await Task.Run(work); }
        catch (Exception ex)
        {
            Log.Write("ОШИБКА: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { SetBusy(false); }
    }

    private async Task OnZapretOn()
    {
        if (_strategy.SelectedItem is not Strategy s) return;
        await Busy(() =>
        {
            Controller.EnableZapret(_profile, s);
            Log.Write("Готово. Полностью перезапустите Discord (выход из трея) и обновите вкладку YouTube.");
        });
    }

    private async Task OnDryRun()
    {
        if (_strategy.SelectedItem is not Strategy s) return;
        await Busy(() =>
        {
            var (ok, output) = ZapretEngine.DryRun(_profile, s);
            Log.Write($"Проверка параметров «{s.Name}»: {(ok ? "OK" : "ОШИБКА")}");
            if (!ok) Log.Write(output);
        });
    }

    private async Task OnCheck()
    {
        if (_busy) return;
        SetBusy(true);
        try
        {
            Log.Write("Проверяю доступность Discord и YouTube…");
            var r = await Checker.RunAsync(_profile);
            Log.Write($"Результат {r.Summary}{(r.AllOk ? " — всё доступно" : "")}{Environment.NewLine}{r}");
        }
        finally { SetBusy(false); }
    }

    private async Task OnAuto()
    {
        if (_autoCts != null) { _autoCts.Cancel(); return; }

        var conflicts = ZapretEngine.FindConflicts();
        conflicts.AddRange(OtherVpn.Active().Select(v => "VPN: " + v));
        if (conflicts.Count > 0 &&
            MessageBox.Show(this, "Включены программы, которые помешают или исказят проверку:\n\n• " + string.Join("\n• ", conflicts) +
                                  "\n\nОтключите их (Happ, WARP, AmneziaVPN, Check Point). Продолжить всё равно?", "Конфликт",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        _autoCts = new CancellationTokenSource();
        var ct = _autoCts.Token;
        SetBusy(true, autoMode: true);
        try
        {
            var p = _profile;
            Log.Write("=== Автоподбор ===");
            await Task.Run(Controller.StopAll, ct);

            Log.Write("Проверка без обхода…");
            var direct = await Checker.RunAsync(p, ct);
            Log.Write($"Без обхода: {direct.Summary}{Environment.NewLine}{direct}");
            if (direct.AllOk &&
                MessageBox.Show(this, "Discord и YouTube открываются и без обхода (возможно, блокировка сейчас не действует).\n" +
                                      "Всё равно подобрать стратегию?", "Автоподбор",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                Log.Write("Автоподбор отменён — обход не нужен.");
                new State().Save();
                return;
            }

            Strategy? found = null, best = null;
            CheckResult? bestRes = null;
            var list = p.Strategies!;
            for (var i = 0; i < list.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var s = list[i];
                Log.Write($"[{i + 1}/{list.Count}] {s.Name}…");
                var run = await Task.Run(() => ZapretEngine.StartTest(p, s), ct);
                await Task.Delay(1500, ct);
                if (!run.Alive && p.CanFallback)
                {
                    Log.Write("   winws не принял основной фильтр:" + Environment.NewLine + run.Output +
                              Environment.NewLine + "   Перехожу на запасной фильтр (без расширенного голоса).");
                    run.Dispose();
                    p.FallbackActive = true;
                    run = await Task.Run(() => ZapretEngine.StartTest(p, s), ct);
                    await Task.Delay(1500, ct);
                }
                using (run)
                {
                    if (!run.Alive)
                    {
                        Log.Write("   winws завершился с ошибкой:" + Environment.NewLine + run.Output);
                        continue;
                    }
                    var r = await Checker.RunAsync(p, ct);
                    Log.Write($"   {r.Summary}{Environment.NewLine}{r}");
                    if (bestRes == null || r.Passed > bestRes.Passed) { best = s; bestRes = r; }
                    if (r.AllOk) { found = s; }
                }
                await Task.Delay(400, ct); // дать WinDivert освободиться
                if (found != null) break;
            }

            var pick = found;
            if (pick == null && best != null && bestRes!.Passed > direct.Passed)
            {
                if (MessageBox.Show(this,
                        $"Ни одна стратегия не прошла все проверки.\nЛучшая: «{best.Name}» ({bestRes.Summary}).\n\n" +
                        "Включить её? (Иначе — попросите новый конфиг стратегий или используйте VPN.)",
                        "Автоподбор", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    pick = best;
            }

            if (pick != null)
            {
                await Task.Run(() => Controller.EnableZapret(p, pick), ct);
                _strategy.SelectedItem = pick;
                Log.Write($"Включена стратегия «{pick.Name}». Полностью перезапустите Discord и браузер.");
                if (found != null)
                    MessageBox.Show(this, $"Найдена рабочая стратегия: «{pick.Name}».\nОна будет включаться автоматически при старте Windows.\n\nПолностью перезапустите Discord (выход из трея) и браузер.",
                        "Готово", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                new State().Save();
                Log.Write("Рабочая стратегия не найдена. Варианты: загрузить свежий конфиг (Импорт) или VPN AmneziaWG.");
                MessageBox.Show(this, "Рабочая стратегия не найдена.\n\n• Попросите свежий конфиг стратегий и загрузите его кнопкой «Импорт конфига»\n• или используйте режим VPN AmneziaWG.",
                    "Автоподбор", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        catch (OperationCanceledException)
        {
            Log.Write("Автоподбор остановлен. Обход выключен.");
            new State().Save();
        }
        catch (Exception ex)
        {
            Log.Write("ОШИБКА: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _autoCts.Dispose();
            _autoCts = null;
            SetBusy(false);
        }
    }

    private async Task OnAwgLoad()
    {
        using var dlg = new OpenFileDialog { Filter = "AmneziaWG / WireGuard (*.conf)|*.conf|Все файлы|*.*", Title = "Конфиг AmneziaWG" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        await ImportAny(dlg.FileName);
    }

    /// <summary>Тип файла определяется по содержимому, а не по кнопке/расширению.</summary>
    private async Task ImportAny(string path)
    {
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }

        var t = text.TrimStart('﻿', ' ', '\t', '\r', '\n');
        var isAwg = text.Contains("[Interface]", StringComparison.OrdinalIgnoreCase) &&
                    text.Contains("[Peer]", StringComparison.OrdinalIgnoreCase);
        var isJson = t.StartsWith('{') || t.StartsWith("//");

        if (isAwg)
        {
            await Busy(() =>
            {
                AwgEngine.Import(path);
                if (AwgEngine.IsRunning) Controller.EnableAwg(_profile); // применить новый конфиг сразу
            });
        }
        else if (isJson)
        {
            await Busy(() =>
            {
                var p = Profile.Import(text);
                _profile = p;
                Log.Write($"Импортирован конфиг «{p.Name}» v{p.Version}: стратегий {p.Strategies!.Count}, доменов {p.Domains!.Count}");
                ReapplyAfterProfileChange();
            });
            FillStrategies();
        }
        else
        {
            Log.Write($"Импорт: {Path.GetFileName(path)} — неизвестный формат");
            MessageBox.Show(this, "Файл не похож ни на профиль стратегий (.json), ни на конфиг AmneziaWG (.conf).",
                "Импорт", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task OnAwgOn()
    {
        var vpns = OtherVpn.Active();
        if (vpns.Count > 0 &&
            MessageBox.Show(this, "Включены другие VPN:\n\n• " + string.Join("\n• ", vpns) +
                                  "\n\nС ними туннель часто не может связаться с сервером. Отключите их. Продолжить всё равно?",
                "Другие VPN", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;
        await Busy(() =>
        {
            Controller.EnableAwg(_profile);
            Log.Write("VPN включён. Полностью перезапустите Discord и браузер.");
        });
    }

    private async Task OnImport()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "Конфиги (*.json;*.conf;*.txt)|*.json;*.conf;*.txt|Все файлы|*.*",
            Title = "Импорт конфига",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        await ImportAny(dlg.FileName);
    }

    private async Task OnReset()
    {
        if (MessageBox.Show(this, "Удалить загруженный конфиг и вернуть встроенный?", "Сброс",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        await Busy(() =>
        {
            if (File.Exists(Paths.ProfileFile)) File.Delete(Paths.ProfileFile);
            _profile = Profile.LoadDefault();
            Log.Write("Возвращён встроенный конфиг.");
            ReapplyAfterProfileChange();
        });
        FillStrategies();
    }

    /// <summary>Если обход включён — перезапустить с новыми списками/стратегиями.</summary>
    private void ReapplyAfterProfileChange()
    {
        var st = State.Load();
        if (st.Mode == "zapret")
        {
            var s = _profile.FindStrategy(st.StrategyId);
            if (s == null)
            {
                Log.Write("Прежней стратегии нет в новом конфиге — запустите «Автоподбор».");
                Controller.StopAll();
                new State().Save();
                return;
            }
            Controller.EnableZapret(_profile, s);
            Log.Write($"Обход перезапущен с новым конфигом («{s.Name}»).");
        }
        else if (st.Mode == "awg" && AwgEngine.IsInstalled)
        {
            Controller.EnableAwg(_profile);
        }
    }

    private async Task OnExportLogs()
    {
        if (_busy) return;
        using var dlg = new SaveFileDialog
        {
            Filter = "ZIP (*.zip)|*.zip",
            FileName = Diagnostics.DefaultFileName,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Title = "Куда сохранить логи",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        SetBusy(true);
        try
        {
            await Diagnostics.ExportAsync(dlg.FileName, _profile);
            Log.Write($"Логи сохранены: {dlg.FileName}");
            Process.Start("explorer.exe", $"/select,\"{dlg.FileName}\"");
            MessageBox.Show(this, "Логи сохранены. Пришлите этот zip-файл.\n\nПриватные ключи VPN из него вырезаны.",
                "Готово", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Log.Write("ОШИБКА выгрузки логов: " + ex);
            MessageBox.Show(this, ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { SetBusy(false); }
    }

    private void OnExport()
    {
        using var dlg = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "discord-unblock-profile.json" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllText(dlg.FileName, _profile.ToJson());
        Log.Write($"Конфиг сохранён: {dlg.FileName}");
    }
}

