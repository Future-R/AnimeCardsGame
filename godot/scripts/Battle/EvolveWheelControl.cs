using System;
using System.Collections.Generic;
using AnimeCardsGame.App;
using AnimeCardsGame.Visuals;
using CardGame.Core.Rules;
using Godot;

namespace AnimeCardsGame.Battle;

/// <summary>
/// 波普亚克力风格「进化」11 扇区随机旋转转盘控件：
/// 固定顶针位于 12 点钟方向（-90°）。玩家按下旋转后，按确定性目标扇区执行高速顺时针旋转并平滑减速停针；
/// 若英雄拥有「强运」被动且本回合未触发，落格后可由外层界面触发第二次重转。
/// </summary>
public sealed partial class EvolveWheelControl : Control
{
    private static readonly Color[] SlicePalette =
    {
        new("7C3AED"), // 0 潜行
        new("10B981"), // 1 死触
        new("FFD600"), // 2 +1/+1
        new("FF6B2B"), // 3 +3攻击
        new("FF2E55"), // 4 +3生命
        new("00E5FF"), // 5 魔免
        new("F59E0B"), // 6 嘲讽
        new("FF2E88"), // 7 2连击
        new("FFEE58"), // 8 屏障
        new("EC4899"), // 9 系命
        new("38BDF8"), // 10 突袭
    };

    public IReadOnlyList<string> Labels { get; private set; } = EvolveWheel.Labels;
    private Color[] _activePalette = SlicePalette;
    public float WheelAngleRad { get; private set; }
    public bool IsIdleReady { get; private set; }
    public bool IsSpinning { get; private set; }
    public bool HasLanded { get; private set; }
    public int TargetSliceIndex { get; private set; }

    private float _spinStartAngleRad;
    private float _spinEndAngleRad;
    private float _spinElapsed;
    private const float SpinDurationSec = 1.12f;
    private int _lastTickSlice = -1;

    public event Action<int>? SliceChanged;
    public event Action<int>? SpinLanded;

    public EvolveWheelControl()
    {
        CustomMinimumSize = new Vector2(450f, 450f);
        MouseFilter = MouseFilterEnum.Stop;
    }

    public int CurrentSliceIndex
    {
        get
        {
            if (HasLanded) return TargetSliceIndex;
            int n = Labels.Count;
            if (n <= 0) return 0;
            float span = Mathf.Tau / n;
            float rel = Mathf.PosMod(-WheelAngleRad, Mathf.Tau);
            return Math.Clamp((int)(rel / span), 0, n - 1);
        }
    }

    public void PrepareRoll(int targetSliceIndex, bool autoStartSpin = false) =>
        PrepareCustomRoll(EvolveWheel.Labels, SlicePalette, targetSliceIndex, autoStartSpin);

    public void PrepareCustomRoll(IReadOnlyList<string> labels, Color[] palette, int targetSliceIndex, bool autoStartSpin = false)
    {
        Labels = labels;
        _activePalette = palette.Length > 0 ? palette : SlicePalette;
        TargetSliceIndex = Math.Clamp(targetSliceIndex, 0, Labels.Count - 1);
        IsSpinning = false;
        HasLanded = false;
        IsIdleReady = !autoStartSpin;
        if (IsIdleReady)
        {
            WheelAngleRad = 0.25f;
            _lastTickSlice = CurrentSliceIndex;
            SliceChanged?.Invoke(_lastTickSlice);
            QueueRedraw();
        }
        else
        {
            StartSpinToTarget();
        }
    }

    public void StartSpinToTarget()
    {
        if (IsSpinning || HasLanded) return;
        IsIdleReady = false;
        IsSpinning = true;
        HasLanded = false;
        _spinElapsed = 0f;

        float span = Mathf.Tau / Labels.Count;
        float startMod = Mathf.PosMod(WheelAngleRad, Mathf.Tau);
        _spinStartAngleRad = startMod;

        // 使 TargetSliceIndex 扇区正中心对齐到 12 点钟顶针
        float desiredMod = Mathf.PosMod(-((TargetSliceIndex + 0.5f) * span), Mathf.Tau);
        float deltaMod = Mathf.PosMod(desiredMod - startMod, Mathf.Tau);
        _spinEndAngleRad = startMod + Mathf.Tau * 4f + deltaMod;
        _lastTickSlice = CurrentSliceIndex;

        SoundManager.Play(this, SfxId.CardSelect, pitchScale: 1.18f);
        QueueRedraw();
    }

    public void SnapImmediateToTarget()
    {
        float span = Mathf.Tau / Labels.Count;
        WheelAngleRad = Mathf.PosMod(-((TargetSliceIndex + 0.5f) * span), Mathf.Tau);
        IsIdleReady = false;
        IsSpinning = false;
        HasLanded = true;
        SliceChanged?.Invoke(TargetSliceIndex);
        SpinLanded?.Invoke(TargetSliceIndex);
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } && IsIdleReady)
        {
            AcceptEvent();
            StartSpinToTarget();
        }
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        float dt = (float)delta;

        if (IsIdleReady)
        {
            WheelAngleRad = Mathf.PosMod(WheelAngleRad + dt * 0.42f, Mathf.Tau);
            int cur = CurrentSliceIndex;
            if (cur != _lastTickSlice)
            {
                _lastTickSlice = cur;
                SliceChanged?.Invoke(cur);
            }
            QueueRedraw();
            return;
        }

        if (IsSpinning)
        {
            _spinElapsed += dt;
            float t = Math.Clamp(_spinElapsed / SpinDurationSec, 0f, 1f);
            float eased = 1f - MathF.Pow(1f - t, 3f);
            WheelAngleRad = Mathf.Lerp(_spinStartAngleRad, _spinEndAngleRad, eased);

            int cur = CurrentSliceIndex;
            if (cur != _lastTickSlice)
            {
                _lastTickSlice = cur;
                SoundManager.Play(this, SfxId.UiClick, volumeDb: -13f, pitchScale: 1.35f);
                SliceChanged?.Invoke(cur);
            }

            if (t >= 1f)
            {
                WheelAngleRad = Mathf.PosMod(_spinEndAngleRad, Mathf.Tau);
                IsSpinning = false;
                HasLanded = true;
                SoundManager.Play(this, SfxId.Buff, pitchScale: 1.15f);
                SliceChanged?.Invoke(TargetSliceIndex);
                SpinLanded?.Invoke(TargetSliceIndex);
            }
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        int n = Labels.Count;
        if (n <= 0) return;

        var center = Size * 0.5f + new Vector2(0f, 10f);
        float baseRadius = Math.Min(Size.X, Size.Y) * 0.43f;
        float span = Mathf.Tau / n;
        int activeIdx = CurrentSliceIndex;

        DrawCircle(center, baseRadius + 16f, StudioMaterials.InkBlack);
        DrawArc(center, baseRadius + 11f, 0f, Mathf.Tau, 96, StudioMaterials.PopYellow, 4f, true);

        const int arcSteps = 12;
        var font = AcrylicActors.CjkBadgeFont;

        for (int i = 0; i < n; i++)
        {
            bool isHot = i == activeIdx;
            float r = isHot ? baseRadius + (HasLanded ? 10f : 5f) : baseRadius;
            float a0 = -Mathf.Pi * 0.5f + WheelAngleRad + i * span;
            float a1 = a0 + span;

            var poly = new Vector2[arcSteps + 2];
            poly[0] = center;
            for (int s = 0; s <= arcSteps; s++)
            {
                float a = Mathf.Lerp(a0, a1, (float)s / arcSteps);
                poly[s + 1] = center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            }

            Color fill = _activePalette[i % _activePalette.Length];
            if (HasLanded && !isHot)
                fill = fill.Darkened(0.32f);

            DrawColoredPolygon(poly, fill);
            DrawLine(center, poly[1], StudioMaterials.InkBlack, 3.5f, true);
            DrawArc(center, r, a0, a1, arcSteps, isHot && HasLanded ? Colors.White : StudioMaterials.InkBlack, isHot ? 5f : 3.5f, true);

            float midA = (a0 + a1) * 0.5f;
            var labelCenter = center + new Vector2(Mathf.Cos(midA), Mathf.Sin(midA)) * (r * 0.66f);
            string txt = Labels[i];
            int fontSize = txt.Length >= 4 ? 20 : 22;
            var textSize = font.GetStringSize(txt, HorizontalAlignment.Center, -1, fontSize);

            var pillSize = new Vector2(textSize.X + 16f, textSize.Y + 6f);
            var pillRect = new Rect2(labelCenter - pillSize * 0.5f, pillSize);
            DrawRect(pillRect, isHot ? StudioMaterials.InkBlack : new Color(0.07f, 0.09f, 0.14f, 0.84f), true);
            if (isHot)
                DrawRect(pillRect, StudioMaterials.PopYellow, false, 2.5f);

            Color fg = isHot ? StudioMaterials.PopYellow : Colors.White;
            var baseline = new Vector2(labelCenter.X - textSize.X * 0.5f, labelCenter.Y + textSize.Y * 0.30f);
            DrawString(font, baseline, txt, HorizontalAlignment.Left, -1, fontSize, fg);
        }

        DrawCircle(center, 42f, StudioMaterials.InkBlack);
        DrawCircle(center, 33f, HasLanded ? StudioMaterials.PopGreen : StudioMaterials.PopYellow);
        string hubText = HasLanded ? "OK!" : IsSpinning ? "..." : "GO!";
        var hubSize = AcrylicActors.HeavyFont.GetStringSize(hubText, HorizontalAlignment.Center, -1, 22);
        DrawString(AcrylicActors.HeavyFont, new Vector2(center.X - hubSize.X * 0.5f, center.Y + hubSize.Y * 0.30f), hubText, HorizontalAlignment.Left, -1, 22, StudioMaterials.InkBlack);

        var tip = new Vector2(center.X, center.Y - baseRadius + 14f);
        var outerNeedle = new[]
        {
            tip + new Vector2(0f, 6f),
            tip + new Vector2(-22f, -38f),
            tip + new Vector2(+22f, -38f),
        };
        var innerNeedle = new[]
        {
            tip,
            tip + new Vector2(-14f, -32f),
            tip + new Vector2(+14f, -32f),
        };
        DrawColoredPolygon(outerNeedle, StudioMaterials.InkBlack);
        DrawColoredPolygon(innerNeedle, StudioMaterials.PopRed);
    }
}
