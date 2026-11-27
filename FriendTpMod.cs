using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Kiln;

namespace FriendTp;

// Client -> Server: "schick mir die Spielerliste"
public sealed record ListRequest() : INetMessage<ListRequest>
{
    public void Encode(NetWriter w) { }
    public static ListRequest Decode(ref NetReader r) => new();
}

// Server -> Client: Namen aller anderen Spieler
public sealed record ListReply(string[] Names) : INetMessage<ListReply>
{
    public void Encode(NetWriter w)
    {
        w.UInt16((ushort)Math.Min(Names.Length, 64));
        foreach (var n in Names.Take(64)) w.String(n);
    }
    public static ListReply Decode(ref NetReader r)
    {
        int count = Math.Min((int)r.UInt16(), 64);
        var names = new string[count];
        for (int i = 0; i < count; i++) names[i] = r.String(64);
        return new ListReply(names);
    }
}

// Client -> Server: zu diesem Spieler teleportieren
public sealed record TeleportTo(string Name) : INetMessage<TeleportTo>
{
    public void Encode(NetWriter w) => w.String(Name);
    public static TeleportTo Decode(ref NetReader r) => new(r.String(64));
}

// Server -> Client: Ergebnis als Text
public sealed record TeleportInfo(string Text) : INetMessage<TeleportInfo>
{
    public void Encode(NetWriter w) => w.String(Text);
    public static TeleportInfo Decode(ref NetReader r) => new(r.String(200));
}

/// <summary>Freunde-Teleport: F6 oeffnet eine Liste der Mitspieler, ein Klick teleportiert neben den Freund.</summary>
public sealed class FriendTpMod : Mod
{
    private const string ChannelName = "friend-tp:main";
    private NetChannel? _channel;
    private string[] _names = Array.Empty<string>();
    private string _status = "";
    private UiScreen? _screen;

    public override void OnLoad()
    {
        _channel = Network.Channel(ChannelName, "1")
            // ---- Server ----
            .Register<ListRequest>((m, ctx) =>
            {
                if (!Capabilities.Is("kiln.players")) return;
                var others = Players.All.Where(p => p.Entity != ctx.Player).Select(p => p.Name).ToArray();
                ctx.Reply(new ListReply(others));
            }, NetDirection.ToServer)
            .Register<TeleportTo>((m, ctx) => { _ = HandleTeleport(ctx, m.Name); }, NetDirection.ToServer)
            // ---- Client ----
            .Register<ListReply>((m, ctx) => _names = m.Names, NetDirection.ToClient)
            .Register<TeleportInfo>((m, ctx) => { _status = m.Text; Hud.Toast(m.Text); }, NetDirection.ToClient);

        // Nur im Spiel eines Spielers (nicht auf dem Dedicated Server): Fenster + Taste
        if (Ui.Available)
        {
            _screen = Ui.Screen(UiText.Of(("de", "Freunde-Teleport"), ("en", "Friend teleport")), Draw,
                new UiScreenOptions { Width = 420, Height = 360 });
            KeyBindings.Register("friend-tp.open", "F6", ToggleScreen,
                "Freunde-Teleport oeffnen");
        }
    }

    private void ToggleScreen()
    {
        _screen?.Toggle();
        _status = "";
        _channel?.SendToServer(new ListRequest());
    }

    private void Draw(UiDraw ui)
    {
        ui.Text("Zu einem Mitspieler teleportieren:");
        ui.Separator();
        if (_names.Length == 0) ui.Text("Kein anderer Spieler online.");
        foreach (var name in _names)
        {
            if (ui.Button($"Teleportieren zu {name}", 380, 0))
            {
                _channel?.SendToServer(new TeleportTo(name));
                _screen?.Close();
            }
        }
        ui.Separator();
        if (ui.Button("Aktualisieren", 0, 0)) _channel?.SendToServer(new ListRequest());
        ui.SameLine(0, 8);
        if (ui.Button("Schliessen", 0, 0)) _screen?.Close();
        if (_status.Length > 0) ui.Text(_status);
    }

    private async Task HandleTeleport(NetContext ctx, string name)
    {
        try
        {
            if (!Capabilities.Is("kiln.players")) { ctx.Reply(new TeleportInfo("Spielerliste nicht verfuegbar.")); return; }
            var target = Players.All.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (target == null || target.Entity == ctx.Player)
            { ctx.Reply(new TeleportInfo("Spieler nicht gefunden.")); return; }
            if (!Teleport.Available)
            { ctx.Reply(new TeleportInfo("Teleport ist auf diesem Server nicht verfuegbar.")); return; }
            var result = await Teleport.ToEntity(ctx.Player, target.Entity, 1.5,
                new TeleportOptions { FindGround = true, Checkpoint = true });
            ctx.Reply(new TeleportInfo(result.Status == TeleportStatus.Moved
                ? $"Teleportiert zu {target.Name}."
                : $"Teleport fehlgeschlagen: {result.Reason}"));
            Log.Info($"{ctx.Sender.Name} -> {target.Name}: {result.Status} {result.Reason}");
        }
        catch (Exception e)
        {
            Log.Info($"Teleport-Fehler: {e.Message}");
            try { ctx.Reply(new TeleportInfo("Teleport-Fehler.")); } catch { }
        }
    }
}
