using CardGame.Core.Util;
using Godot;

namespace AnimeCardsGame.App;

/// <summary>占位主菜单：验证 Godot 能调用 CardGame.Core。M3 时替换为正式主菜单。</summary>
public partial class MainMenu : Control
{
    public override void _Ready()
    {
        var rng = new DeterministicRng(12345);
        GetNode<Label>("Title").Text = $"AnimeCardsGame\nCore OK (rng={rng.NextInt(100)})";
    }
}
