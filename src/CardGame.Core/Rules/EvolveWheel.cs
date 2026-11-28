using System;
using System.Collections.Generic;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;

namespace CardGame.Core.Rules;

/// <summary>
/// 「进化」转盘固定 11 个扇区的规范定义与结算（按顺时针固定顺序）。
/// </summary>
public static class EvolveWheel
{
    public const int OptionCount = 11;

    public static readonly IReadOnlyList<string> Labels = new[]
    {
        "潜行",
        "死触",
        "+1/+1",
        "+3攻击",
        "+3生命",
        "魔免",
        "守护",
        "2连击",
        "屏障",
        "系命",
        "突袭",
    };

    public static void ApplyOption(GameState state, Entity target, int optionIndex, string sourceCardId, List<GameEvent> events)
    {
        if (optionIndex < 0 || optionIndex >= OptionCount)
            throw new ArgumentOutOfRangeException(nameof(optionIndex), $"无效进化转盘索引：{optionIndex}");

        var enc = new Enchantment
        {
            Id = state.NextEnchantmentId++,
            SourceCardId = sourceCardId,
        };

        switch (optionIndex)
        {
            case 0:
                enc.GrantedKeywords = KeywordFlags.Stealth;
                target.Enchantments.Add(enc);
                events.Add(new KeywordGrantedEvt(target.Id, Keyword.Stealth));
                break;
            case 1:
                enc.GrantedKeywords = KeywordFlags.Deathtouch;
                target.Enchantments.Add(enc);
                events.Add(new KeywordGrantedEvt(target.Id, Keyword.Deathtouch));
                break;
            case 2:
                enc.AtkDelta = 1;
                enc.HpDelta = 1;
                target.Enchantments.Add(enc);
                events.Add(new BuffedEvt(target.Id, 1, 1));
                break;
            case 3:
                enc.AtkDelta = 3;
                target.Enchantments.Add(enc);
                events.Add(new BuffedEvt(target.Id, 3, 0));
                break;
            case 4:
                enc.HpDelta = 3;
                target.Enchantments.Add(enc);
                events.Add(new BuffedEvt(target.Id, 0, 3));
                break;
            case 5:
                enc.GrantedKeywords = KeywordFlags.Spellproof;
                target.Enchantments.Add(enc);
                events.Add(new KeywordGrantedEvt(target.Id, Keyword.Spellproof));
                break;
            case 6:
                enc.GrantedKeywords = KeywordFlags.Taunt;
                target.Enchantments.Add(enc);
                events.Add(new KeywordGrantedEvt(target.Id, Keyword.Taunt));
                break;
            case 7:
                enc.MultiStrike = 2;
                target.Enchantments.Add(enc);
                events.Add(new MultiStrikeGrantedEvt(target.Id, 2));
                break;
            case 8:
                enc.GrantedKeywords = KeywordFlags.DivineShield;
                target.Enchantments.Add(enc);
                events.Add(new KeywordGrantedEvt(target.Id, Keyword.DivineShield));
                break;
            case 9:
                enc.GrantedKeywords = KeywordFlags.Lifesteal;
                target.Enchantments.Add(enc);
                events.Add(new KeywordGrantedEvt(target.Id, Keyword.Lifesteal));
                break;
            case 10:
                enc.GrantedKeywords = KeywordFlags.Rush;
                target.Enchantments.Add(enc);
                events.Add(new KeywordGrantedEvt(target.Id, Keyword.Rush));
                break;
        }

        events.Add(new MinionEvolvedEvt(target.OwnerSeat, target.Id, optionIndex, Labels[optionIndex]));
    }
}
