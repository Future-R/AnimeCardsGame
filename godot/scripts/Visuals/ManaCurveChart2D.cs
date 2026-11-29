using System;
using System.Collections.Generic;
using Godot;

namespace AnimeCardsGame.Visuals;

/// <summary>
/// 极简波普风格法力曲线柱状图（统计主卡组 0~7+ 费分布，绝不计入额外卡组）。
/// 同时适配亮色面板（普通构筑）与深色展台（肉鸽构筑）。
/// </summary>
public sealed partial class ManaCurveChart2D : Control
{
    private readonly int[] _buckets = new int[8]; // 0, 1, 2, 3, 4, 5, 6, 7+
    private readonly bool _darkTheme;

    public ManaCurveChart2D(bool darkTheme = false)
    {
        _darkTheme = darkTheme;
        CustomMinimumSize = new Vector2(0f, 84f);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public void SetCosts(IEnumerable<int> mainDeckCosts)
    {
        Array.Clear(_buckets);
        foreach (int c in mainDeckCosts)
        {
            int idx = Math.Clamp(c, 0, 7);
            _buckets[idx]++;
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        var sz = Size;
        if (sz.X < 40f || sz.Y < 40f) return;

        Color bg = _darkTheme ? new Color("0E1525") : new Color("F1F5F9");
        Color border = _darkTheme ? new Color("2B3754") : new Color("CBD5E1");
        Color axisCol = _darkTheme ? new Color("334155") : new Color("94A3B8");
        Color labelCol = _darkTheme ? new Color("94A3B8") : new Color("475569");
        Color countCol = _darkTheme ? Colors.White : StudioMaterials.InkBlack;
        Color barEmpty = _darkTheme ? new Color("1A243B") : new Color("E2E8F0");
        Color barTop = _darkTheme ? StudioMaterials.TeamACyan : new Color("0EA5E9");
        Color barBot = _darkTheme ? new Color("0284C7") : new Color("0369A1");

        // 外框底板
        DrawRect(new Rect2(Vector2.Zero, sz), bg, filled: true);
        DrawRect(new Rect2(0.5f, 0.5f, sz.X - 1f, sz.Y - 1f), border, filled: false, width: 1.4f);

        int maxVal = 4;
        for (int i = 0; i < 8; i++)
            if (_buckets[i] > maxVal) maxVal = _buckets[i];

        const float padX = 12f;
        const float topArea = 18f;
        const float botArea = 20f;
        float barAreaH = Math.Max(14f, sz.Y - topArea - botArea);
        float baseLineY = sz.Y - botArea;

        float usableW = sz.X - padX * 2f;
        float colW = usableW / 8f;
        float barW = Math.Max(12f, colW * 0.58f);

        // 基准横线
        DrawLine(new Vector2(padX, baseLineY), new Vector2(sz.X - padX, baseLineY), axisCol, 1.2f);

        var font = AcrylicActors.HeavyFont;
        for (int i = 0; i < 8; i++)
        {
            float cx = padX + (i + 0.5f) * colW;
            int cnt = _buckets[i];

            // 槽位暗底轨道
            var trackRect = new Rect2(cx - barW * 0.5f, topArea, barW, barAreaH);
            DrawRect(trackRect, barEmpty, filled: true);

            if (cnt > 0)
            {
                float h = Math.Max(4f, barAreaH * ((float)cnt / maxVal));
                var barRect = new Rect2(cx - barW * 0.5f, baseLineY - h, barW, h);
                DrawRect(barRect, barBot, filled: true);
                DrawRect(new Rect2(barRect.Position.X, barRect.Position.Y, barRect.Size.X, Math.Min(h, 4f)), barTop, filled: true);

                string numStr = cnt.ToString();
                Vector2 ns = font.GetStringSize(numStr, HorizontalAlignment.Center, -1f, 13);
                DrawString(font, new Vector2(cx - ns.X * 0.5f, topArea - 3f), numStr, HorizontalAlignment.Left, -1f, 13, countCol);
            }

            string costLbl = i == 7 ? "7+" : i.ToString();
            Vector2 ls = font.GetStringSize(costLbl, HorizontalAlignment.Center, -1f, 13);
            DrawString(font, new Vector2(cx - ls.X * 0.5f, sz.Y - 4f), costLbl, HorizontalAlignment.Left, -1f, 13, labelCol);
        }
    }
}
