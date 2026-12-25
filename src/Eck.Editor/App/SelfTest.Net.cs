using System.Numerics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Eck.Core.Net;

namespace Eck.Editor.App;

/// <summary>
/// «Сеть (прототип)» (spec §16, 0.9.17): the window runs the prototype (an authoritative server and two clients on a
/// simulated lossy network): the three panels are drawn, the players' pictures agree with the server, the door's
/// events reach both once and in order, the network settings reach the running prototype, the keyboard drives player 1;
/// the open level's network description (ids, kinds, rules, link events) is built and saved into the project.
/// </summary>
public sealed partial class SelfTest
{
    private async Task NetChecks()
    {
        if (_window.Project is not { } project || _window.Document is not { } doc)
        {
            Check("«Сеть (прототип)»", false, "нет проекта или уровня");
            return;
        }
        var w = _window.ShowNet();
        await Frames(3);
        w.SetRunning(false);

        // 1. 15 s of bots on 100 ms ± 20, 5 % loss: both connected, the others seen close to the server, the same events
        w.StepTicks(15 * NetServer.DefaultTickRate);
        await Frames(3);
        var s = w.Session;
        var r = s.Report();
        Check("меню «Редакторы» → «Сеть (прототип)»: сервер и два игрока нарисованы, оба подключены; чужой персонаж у каждого рядом с сервером, события двери у обоих те же",
            w.Canvas.DrawnPanels == 3 && w.Canvas.DrawnEntities >= 3 * 6 && s.Clients.All(c => c.Connected) && r.EventsSame && r.DoorToggles >= 1 &&
            r.RemoteMean < 0.05 && r.PacketsLost > 0,
            $"панелей {w.Canvas.DrawnPanels}, отметок {w.Canvas.DrawnEntities}; {r.Summary}");
        PlainShot(w, "net_window.png");

        // 2. the bots stop: in two seconds every client shows the players, the door and the barrel where the server has them
        s.BotsOn = false;
        w.StepTicks(2 * NetServer.DefaultTickRate);
        var still = s.Report();
        Check("игроки стоят 2 с — у обоих клиентов всё там же, где у сервера (≤ 1 см), дверь в том же состоянии",
            still.Converged, $"расхождение {still.FinalError * 1000:0.#} мм");

        // 3. the network settings reach the running prototype; «Заново» starts with them
        T? Control<T>(string tag) where T : Control => w.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => Equals(c.Tag, tag));
        w.SetNetwork(150, 40, 20);
        if (Control<CheckBox>("net-interp") is { } interp)
            interp.IsChecked = false;
        if (Control<CheckBox>("net-lagcomp") is { } lag)
            lag.IsChecked = false;
        await Frames(1);
        bool live = s.Network.LatencyMs == 150 && s.Network.JitterMs == 40 && Math.Abs(s.Network.Loss - 0.2) < 1e-9 && s.Clients.All(c => !c.Interpolate) &&
                    !s.Server.LagCompensation;
        w.Restart();
        await Frames(1);
        var o = w.Session.Options;
        Check("задержка 150 мс ± 40, потери 20 %, без интерполяции и без компенсации задержки — сразу в идущем прототипе; «Заново» — новый прогон с ними",
            live && w.Session != s && o.LatencyMs == 150 && o.JitterMs == 40 && Math.Abs(o.Loss - 0.2) < 1e-9 && !o.Interpolate && !w.Session.Server.LagCompensation,
            $"идущий {live}; новый: {o.LatencyMs} мс ± {o.JitterMs}, потери {o.Loss * 100:0} %, интерполяция {o.Interpolate}, откат {w.Session.Server.LagCompensation}");
        w.SetNetwork(100, 20, 5);
        if (Control<CheckBox>("net-interp") is { } interp2)
            interp2.IsChecked = true;
        if (Control<CheckBox>("net-lagcomp") is { } lag2)
            lag2.IsChecked = true;

        // 4. the keyboard drives player 1: W held for a second moves its own (predicted) character, the server agrees
        w.StepTicks(NetServer.DefaultTickRate);
        var keys = Control<CheckBox>("net-keys");
        if (keys != null)
            keys.IsChecked = true;
        var me = w.Session.Clients[0];
        var from = me.Predicted.Position;
        w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.W, Source = w });
        w.StepTicks(NetServer.DefaultTickRate);
        w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.W, Source = w });
        w.StepTicks(NetServer.DefaultTickRate);
        float moved = Vector2.Distance(from, me.Predicted.Position);
        var server = w.Session.Server.Entities().FirstOrDefault(e => e.NetId == me.PlayerId);
        float agree = Vector2.Distance(me.Predicted.Position, new Vector2(server.Position.X, server.Position.Z));
        // F — a blow: the server gets it (one more attack), the lag compensation on
        int attacks = w.Session.Server.Attacks;
        w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F, Source = w });
        w.StepTicks(2);
        w.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.F, Source = w });
        w.StepTicks(NetServer.DefaultTickRate / 2);
        int blows = w.Session.Server.Attacks - attacks;
        Check("«Игрок 1 — с клавиатуры»: W секунду — свой персонаж прошёл вперёд (≈ 1,6 м), сервер с ним согласен; F — удар дошёл до сервера (с откатом)",
            keys != null && w.Session.Manual != null && moved > 1.0f && moved < 2.2f && agree < 0.02f && blows == 1 && w.Session.Server.LagCompensation,
            $"прошёл {moved:0.00} м; от сервера {agree * 100:0.#} см; ударов у сервера {blows}");
        if (keys != null)
            keys.IsChecked = false;

        // 5. the level's network description: every object an id of its kind, unique; saved into the project
        w.ShowManifest();
        var m = w.Manifest;
        var counts = m?.Counts();
        var file = w.SaveManifest();
        var back = file != null && File.Exists(file) ? NetManifest.Load(file) : null;
        Check("«Сетевое описание уровня»: у каждого объекта уровня сетевой id своего типа (уникальный), правила; «Сохранить в проект» — net/<уровень>.json",
            m != null && m.Entries.Count > 0 && m.Entries.Select(e => e.NetId).Distinct().Count() == m.Entries.Count &&
            counts!.GetValueOrDefault(NetKind.Creature) == doc.Creatures.Count && back?.Entries.Count == m.Entries.Count &&
            file!.Replace('\\', '/').EndsWith(NetManifest.FileFor(doc.Source)) && file.StartsWith(project.Directory),
            m == null ? "описания нет" : $"{m.Level}: {string.Join(", ", counts!.Select(c => $"{NetManifest.KindText(c.Key)} {c.Value}"))}; событий {m.Events.Count}; файл {file}");
        w.Close();
        await Frames(1);
    }
}
