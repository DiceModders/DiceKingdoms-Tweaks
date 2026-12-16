using System;
using DiceModders.ModCore.Tools;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace DiceModders.Tweaks;

using GameBuildingVisual = DiceKingdoms.Game.BuildingVisual;
using GameColoredPaper = DiceKingdoms.Interface.ColoredPaperUtils;
using GamePlayer = DiceKingdoms.Game.Player;
using GamePlayerColor = DiceKingdoms.Game.PlayerColor;
using GameProjectileVisual = DiceKingdoms.Interface.ProjectileVisual;
using GameShipVisual = DiceKingdoms.Interface.ShipVisual;
using GameTint = DiceKingdoms.Interface.ColoredPaperUtils.TintColors;
using GameUnitVisual = DiceKingdoms.Interface.UnitVisual;

/// <summary>
/// Part of "Anonymous attacks": while the rule is on, every OTHER player's ships (attack ships and ship previews), units and projectiles are drawn
/// in grey (a grey copy of your own colours), so attackers cannot be told apart by colour. Islands, buildings and your own models keep their colours.
/// <para>The game colours these models in one place, the <c>ColoredPaperUtils.PlayerColor</c> setter, called with the owner's <c>PlayerColor</c> by
/// <c>CombatInterface.OnPrepareCombat</c> (attack ships), <c>CombatInterface.OnPlanAttack</c> (ship previews), <c>UnitVisual.Init</c> (units),
/// <c>CombatGrid.AddProjectile</c> (projectiles) and <c>BuildingVisual.Apply</c> (buildings, left alone). Units aboard a ship and ragdolls copy the
/// colours of their model (<c>CopyFrom</c>). A prefix gives the setter a grey <c>PlayerColor</c> instead of another player's: its palette is the grey
/// copy, its colour (the outline drawn through buildings) a grey. Ship previews are also tinted with the owner's colour
/// (<c>TilePointer.PreviewTintFromColor</c>, then <c>Tint</c>); a postfix on <c>Tint</c> tints a grey model with the grey colour instead.</para>
/// Only drawing changes, on this computer.
/// </summary>
internal static class AnonymousColours
{
    // ColoredPaperUtils.overrides (ColoredPaperOverrides.Overrides): colour palette 0x30, colour tint 0x38, emission tint 0x48 (game v1.0.4, dump.cs)
    private const int OverridesPalette = 0x30, OverridesTint = 0x38, OverridesEmission = 0x48;

    private static GamePlayerColor _grey;     // the grey stand-in for every other player
    private static IntPtr _greyOf;            // the local player's PlayerColor it was made from
    private static Texture2D _greyPalette;
    private static bool _retinting;

    internal static void Install(Patcher patcher)
    {
        patcher.Patch(typeof(GameColoredPaper), "set_PlayerColor", typeof(AnonymousColours), prefix: nameof(PlayerColorPrefix));
        patcher.Patch(typeof(GameColoredPaper), nameof(GameColoredPaper.Tint), typeof(AnonymousColours), postfix: nameof(TintPostfix));
    }

    internal static void PlayerColorPrefix(GameColoredPaper __instance, ref GamePlayerColor __0)
    {
        if (!AnonymousAttacks.Active || __0 == null || __instance == null) return;
        try
        {
            var mine = GamePlayer.LocalPlayer?.Color;
            if (mine == null || __0.Pointer == mine.Pointer || !IsMatchModel(__instance)) return;
            var grey = GreyOf(mine);
            if (grey != null) __0 = grey;
        }
        catch (Exception e) { Plugin.L.LogWarning("anonymous colours: " + e.Message); }
    }

    /// <summary>A grey model was tinted with its owner's colour (a ship preview): tint it with the grey colour instead, same strength.</summary>
    internal static void TintPostfix(GameColoredPaper __instance)
    {
        if (_retinting || _greyPalette == null || __instance == null || !AnonymousAttacks.Active) return;
        try
        {
            IntPtr p = __instance.Pointer;
            if (Mem.ReadPtr(p, OverridesPalette) != _greyPalette.Pointer) return;   // not a model made grey here
            Color tint = ReadColor(p, OverridesTint), emission = ReadColor(p, OverridesEmission);
            if (IsGrey(tint) && IsGrey(emission)) return;
            Color g = _grey._Color_k__BackingField;
            var grey = new GameTint { color = new Color(g.r, g.g, g.b, tint.a), emission = new Color(g.r, g.g, g.b, emission.a) };
            _retinting = true;
            try { __instance.Tint(grey); }
            finally { _retinting = false; }
        }
        catch (Exception e) { Plugin.L.LogWarning("anonymous colours (tint): " + e.Message); }
    }

    /// <summary>A unit, ship or projectile of the match (not a building: a dock's ship takes its colours from the building).</summary>
    private static bool IsMatchModel(GameColoredPaper paper)
    {
        var go = paper.gameObject;
        if (go == null || go.GetComponent<GameBuildingVisual>() != null) return false;
        return go.GetComponent<GameUnitVisual>() != null || go.GetComponent<GameShipVisual>() != null || go.GetComponent<GameProjectileVisual>() != null;
    }

    /// <summary>The grey PlayerColor for <paramref name="mine"/>: the grey copy of its palette and a grey of its colour (what the setter reads).</summary>
    private static GamePlayerColor GreyOf(GamePlayerColor mine)
    {
        if (_grey != null && _greyOf == mine.Pointer) return _grey;
        var palette = mine.CustomColorPalette;
        if (palette == null) return null;
        var grey = new GamePlayerColor(IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<GamePlayerColor>.NativeClassPtr));
        Color c = mine.Color;
        float l = Luminance(c.r, c.g, c.b);
        grey._CustomColorPalette_k__BackingField = GreyPalette(palette);
        grey._Color_k__BackingField = new Color(l, l, l, c.a);
        grey._Name_k__BackingField = mine.Name;
        _grey = grey;
        _greyOf = mine.Pointer;
        return _grey;
    }

    /// <summary>A grey copy of a palette (luminance of every pixel), made through the GPU so it works whatever the palette's format.</summary>
    private static Texture2D GreyPalette(Texture2D source)
    {
        var rt = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var previous = RenderTexture.active;
        Graphics.Blit(source, rt);
        RenderTexture.active = rt;
        var copy = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false) { filterMode = source.filterMode, wrapMode = source.wrapMode };
        copy.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(rt);
        var px = copy.GetPixels32();
        for (int i = 0; i < px.Length; i++)
        {
            byte l = (byte)Math.Clamp((int)Luminance(px[i].r, px[i].g, px[i].b), 0, 255);
            px[i] = new Color32(l, l, l, px[i].a);
        }
        copy.SetPixels32(px);
        copy.Apply(false, true);
        if (_greyPalette != null) UnityEngine.Object.Destroy(_greyPalette);
        _greyPalette = copy;
        return copy;
    }

    private static float Luminance(float r, float g, float b) => 0.3f * r + 0.59f * g + 0.11f * b;

    private static Color ReadColor(IntPtr obj, int offset) =>
        new(F(obj, offset), F(obj, offset + 4), F(obj, offset + 8), F(obj, offset + 12));

    private static float F(IntPtr obj, int offset) => BitConverter.Int32BitsToSingle(Mem.ReadInt(obj, offset));

    private static bool IsGrey(Color c) => Math.Abs(c.r - c.g) < 0.002f && Math.Abs(c.g - c.b) < 0.002f;
}
