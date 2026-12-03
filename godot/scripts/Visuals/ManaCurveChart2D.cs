using System;
using System.Collections.Generic;
using Godot;

namespace AnimeCardsGame.Visuals;

/// <summary>
/// 二次元潮玩风格法力曲线柱状图（统计主卡组 0~7+ 费分布，绝不计入额外卡组）。
/// 适配潮玩机能深色侧舱（默认深色）与浅色底板。
/// </summary>
public sealed partial class ManaCurveChart2D : Control
{
    private readonly int[] _buckets = new int[8]; // 0, 1, 2, 3, 4, 5, 6, 7+
    private readonly bool _darkTheme;

    public ManaCurveChart2D(bool darkTheme = true)
    {
        _darkTheme = darkTheme;
        CustomMinimumSize = new Vector2(0f, 82f);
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

        Color bg = _darkTheme ? new Color("121723") : new Color("F1F5F9");
        Color border = _darkTheme ? new Color("2E3B59") : new Color("CBD5E1");
        Color axisCol = _darkTheme ? new Color("334155") : new Color("94A3B8");
        Color labelCol = _darkTheme ? new Color("94A3B8") : new Color("475569");
        Color countCol = _darkTheme ? ToyUiKit.PopYellow : StudioMaterials.InkBlack;
        Color barEmpty = _darkTheme ? new Color("1C2438") : new Color("E2E8F0");
        Color barTop = _darkTheme ? ToyUiKit.ElectricCyan : new Color("0EA5E9");
        Color barBot = _darkTheme ? new Color("0284C7") : new Color("0369A1");

        DrawStyleBox(new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
            CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10, CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10,
        }, new Rect2(Vector2.Zero, sz));

        int maxVal = 4;
        for (int i = 0; i < 8; i++)
            if (_buckets[i] > maxVal) maxVal = _buckets[i];

        const float padX = 12f;
        const float topArea = 18f;
        const float botArea = 19f;
        float barAreaH = Math.Max(14f, sz.Y - topArea - botArea);
        float baseLineY = sz.Y - botArea;

        float usableW = sz.X - padX * 2f;
        float colW = usableW / 8f;
        float barW = Math.Max(13f, colW * 0.60f);

        DrawLine(new Vector2(padX, baseLineY), new Vector2(sz.X - padX, baseLineY), axisCol, 1.4f);

        var font = AcrylicActors.HeavyFont;
        for (int i = 0; i < 8; i++)
        {
            float cx = padX + (i + 0.5f) * colW;
            int cnt = _buckets[i];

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
