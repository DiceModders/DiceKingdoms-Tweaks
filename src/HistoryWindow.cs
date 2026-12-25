using System;
using DiceModders.UiKit;
using DiceModders.UiKit.Custom;
using DiceModders.UiKit.Native;

namespace DiceModders.Tweaks;

/// <summary>The chat + event history window, opened from the top bar (or the Settings row). It redraws when <see cref="History.Changed"/> fires.</summary>
internal static class HistoryWindow
{
    private const int MaxLines = 400;   // one TextMeshPro mesh holds about 16k characters; 400 short lines stay below that

    private static UiScope _ui;
    private static TopBarButtonHandle _button;
    private static UiWindow _window;
    private static UiText _text, _status;
    private static UiScroll _scroll;
    private static UiTabs _tabs;
    private static bool _showChat = true, _showEvents = true;

    internal static void Install(UiScope ui)
    {
        _ui = ui;
        _ui?.WhenReady(s => _button = s.Native.TopBar.AddIconButton("research", Tx.T("history.tooltip"), Toggle, 20));
        DiceModders.ModCore.ModCore.Texts.LanguageChanged += () => _button?.SetTooltip(Tx.T("history.tooltip"));   // the tooltip in the new language
        History.Changed += Redraw;
    }

    internal static void RefreshButton() => _button?.SetVisible(Plugin.On);

    internal static void Toggle()
    {
        if (_window != null) { _window.Close(); return; }
        _window = _ui?.Custom.Window(w =>
        {
            w.Title(Tx.T("history.title")).Size(560f, 480f).Position(40f, 40f).Draggable().Closable().Fullscreenable().FullscreenButton();
            w.OnClose(() => { _window = null; _text = _status = null; _scroll = null; _tabs = null; });
            // the game's own tab titles (UiKit 1.2): all / chat / events; Save next to the status line below
            _tabs = w.Body.Tabs(new[] { Tx.T("history.all"), Tx.T("history.chat"), Tx.T("history.events") }, TabOf(_showChat, _showEvents),
                tab => Filter(tab != 2, tab != 1));
            _scroll = w.Body.Scroll(s => _text = s.Paragraph(""))?.FillWidth().FillHeight() as UiScroll;
            w.Body.Row(row =>
            {
                _status = row.Text("")?.FillWidth();
                row.Button(Tx.T("history.save"), Save)?.FixedW(140f);
            })?.Height(36f);
        });
        Filter(_showChat, _showEvents);
    }

    private static void Filter(bool chat, bool events)
    {
        _showChat = chat; _showEvents = events;
        _tabs?.Select(TabOf(chat, events));
        Redraw();
    }

    /// <summary>0 = all, 1 = chat, 2 = events.</summary>
    private static int TabOf(bool chat, bool events) => chat && events ? 0 : chat ? 1 : 2;

    private static void Redraw()
    {
        if (_window == null || _text == null) return;
        _text.Value = History.Render(_showChat, _showEvents, MaxLines);
        if (_status != null) _status.Value = Tx.T("history.status", History.Count, MaxLines);
        _scroll?.ToBottom();
    }

    private static void Save()
    {
        try { var path = History.Save(); if (_status != null) _status.Value = Tx.T("history.saved", path); }
        catch (Exception e) { if (_status != null) _status.Value = Tx.T("history.failed", e.Message); }
    }
}
