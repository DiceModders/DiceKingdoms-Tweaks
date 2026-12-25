using System;
using System.Collections.Generic;
using System.Linq;
using DiceModders.ModCore;
using DiceModders.ModCore.Tools;
using DiceModders.UiKit;
using DiceModders.UiKit.Custom;
using DiceModders.UiKit.Native;

namespace DiceModders.Tweaks;

using Core = DiceModders.ModCore.ModCore;

/// <summary>
/// The host chooses who becomes the next host.
/// How the game picks one (MainMenu.UpdateJoiningLobby, local function HostConsensus): the host writes an ordered candidate list into the Steam lobby
/// data "players" (one line per player: "P" + Steam id, or "AI" + name). When the host disappears, every client keeps the candidates that are still alive
/// and the FIRST of them wins (all votes still point at the old host, so they tie and the earliest entry wins). Moving the chosen player to the front of
/// that list is all that is needed.
/// Before the match the host's lobby routine writes the list again every 0.1 s, a last time right after the match has started; a postfix on that routine
/// puts the choice back after every rewrite. (The game's RefreshPlayers does the writing, but it is compiled into the routine: nothing calls it.)
/// During the match nobody writes the list, so a choice made then is written at once and stays.
/// </summary>
internal static class NextHost
{
    private const string ListKey = "players";   // MainMenu.LobbyConsts.PLAYERS
    private static string EntryOf(ulong steamId) => "P" + steamId;   // LobbyConsts.PLAYERS_PLAYER

    internal static ulong Chosen { get; private set; }
    private static bool _failed;
    private static UiScope _ui;
    private static TopBarButtonHandle _button;
    private static UiWindow _window;
    private static UiDropdown _dropdown;
    private static UiText _status;
    private static readonly List<LobbyMember> Candidates = new();

    internal static void Install(Patcher patcher)
    {
        // the routine is a coroutine inside the compiler's closure class that holds "waitStartTime" (its generated names are not usable)
        var routine = typeof(DiceKingdoms.Meta.MainMenu).GetNestedTypes().FirstOrDefault(t => t.GetProperty("waitStartTime") != null)?
            .GetNestedTypes().FirstOrDefault(t => t.GetMethod("MoveNext") != null);
        if (routine != null) patcher.Patch(routine, "MoveNext", typeof(NextHost), postfix: nameof(AfterLobbyRoutine));
        else Plugin.L.LogWarning("next host: the game's lobby routine was not found; choose the next host after the match has started");
        Core.Lobby.Changed += OnLobbyChanged;
    }

    internal static void InstallButton(UiScope ui)
    {
        _ui = ui;
        _ui?.WhenReady(s => { _button = s.Native.TopBar.AddIconButton("host", Tx.T("nexthost.tooltip"), Toggle, 21); RefreshButton(); });
        DiceModders.ModCore.ModCore.Texts.LanguageChanged += () => _button?.SetTooltip(Tx.T("nexthost.tooltip"));   // the tooltip in the new language
    }

    internal static void RefreshButton() => _button?.SetVisible(Plugin.On && Core.Lobby.InLobby && Core.Lobby.IsHost);

    internal static void AfterLobbyRoutine() { if (Chosen != 0) Enforce(); }

    private static void OnLobbyChanged()
    {
        if (!Core.Lobby.InLobby) Chosen = 0;
        RefreshButton();
        if (Chosen != 0) Enforce();
        if (_window != null) FillCandidates();
    }

    private static void Choose(ulong steamId)
    {
        Chosen = steamId;
        if (steamId == 0) { Status(Tx.T("nexthost.auto")); return; }
        Status(Enforce() ? Tx.T("nexthost.done") : Tx.T("nexthost.saved"));
    }

    /// <summary>Moves the chosen player to the front of the candidate list. True when the list is (now) in the wanted order.</summary>
    private static bool Enforce()
    {
        if (!Plugin.On || Chosen == 0 || !Core.Lobby.IsHost || Core.Lobby.Current is not Steamworks.Data.Lobby lobby) return false;
        try
        {
            string entry = EntryOf(Chosen);
            var lines = new List<string>((lobby.GetData(ListKey) ?? "").Split('\n'));
            int at = lines.IndexOf(entry);
            if (at == 0) return true;
            if (at < 0)
            {
                // not in the list yet while still joining: the next rewrite has the player; gone from the lobby: back to automatic
                if (!Core.Lobby.Members.Any(m => m.SteamId == Chosen)) { Chosen = 0; Status(Tx.T("nexthost.left")); }
                return false;
            }
            lines.RemoveAt(at);
            lines.Insert(0, entry);
            return lobby.SetData(ListKey, string.Join("\n", lines));
        }
        catch (Exception e)
        {
            if (!_failed) Plugin.L.LogWarning("next host: " + e.Message);   // once: this can run ten times a second in the lobby
            _failed = true;
            return false;
        }
    }

    // ---- window

    private static void Toggle()
    {
        if (_window != null) { _window.Close(); return; }
        _window = _ui?.Custom.Window(w =>
        {
            w.Title(Tx.T("nexthost.title")).Size(420f, 260f).Center().Draggable().Closable();
            w.OnClose(() => { _window = null; _dropdown = null; _status = null; });
            w.Body.Paragraph(Tx.T("nexthost.help"));
            _dropdown = w.Body.Dropdown(new[] { Tx.T("nexthost.automatic") }, 0, i => Choose(i <= 0 || i > Candidates.Count ? 0 : Candidates[i - 1].SteamId));
            _status = w.Body.Paragraph(Chosen == 0 ? Tx.T("nexthost.auto") : Tx.T("nexthost.set"));
        });
        FillCandidates();
    }

    private static void FillCandidates()
    {
        Candidates.Clear();
        Candidates.AddRange(Core.Lobby.Members.Where(m => !m.IsLocal));
        _dropdown?.Options(new[] { Tx.T("nexthost.automatic") }.Concat(Candidates.Select(m => m.Name)));
        int i = Candidates.FindIndex(m => m.SteamId == Chosen);
        _dropdown?.Set(i < 0 ? 0 : i + 1);
    }

    private static void Status(string text) { if (_status != null) _status.Value = text; }
}
