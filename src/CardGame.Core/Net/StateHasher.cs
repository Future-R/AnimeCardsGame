using System.Collections.Generic;
using System.Text.Json;
using CardGame.Core.Data;
using CardGame.Core.Model;

namespace CardGame.Core.Net;

/// <summary>
/// 确定性 FNV-1a 64 位状态哈希器（绝不使用 string.GetHashCode / Object.GetHashCode）。
/// 用于联机每回合末 desync 校验与测试验证。
/// </summary>
public static class StateHasher
{
    private const ulong OffsetBasis = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;

    public static ulong Hash(GameState s)
    {
        ulong h = OffsetBasis;
        Mix(ref h, (int)s.Phase);
        Mix(ref h, s.FirstTeam);
        Mix(ref h, s.CurrentTeam);
        Mix(ref h, s.TurnNumber);
        Mix(ref h, s.LandmarkLockSeat);
        Mix(ref h, s.LandmarkLockExpireTurn);
        Mix(ref h, s.WinningTeam ?? -99);
        Mix(ref h, (int)s.Rng.S0);
        Mix(ref h, (int)s.Rng.S1);
        Mix(ref h, (int)s.Rng.S2);
        Mix(ref h, (int)s.Rng.S3);
        Mix(ref h, s.NextPlayOrder);
        Mix(ref h, s.NextEnchantmentId);
        if (s.Config.RogueFloor != 0 || s.Config.RogueOpeningCurse)
        {
            Mix(ref h, s.Config.RogueFloor);
            MixBool(ref h, s.Config.RogueOpeningCurse);
        }

        Mix(ref h, s.Players.Length);
        for (int i = 0; i < s.Players.Length; i++)
        {
            var p = s.Players[i];
            Mix(ref h, p.Seat);
            Mix(ref h, p.Team);
            MixStr(ref h, p.HeroId);
            Mix(ref h, p.HeroEntityId);
            MixBool(ref h, p.IsAlive);
            MixBool(ref h, p.MulliganDone);
            MixBool(ref h, p.TurnEnded);
            Mix(ref h, p.Mana);
            Mix(ref h, p.MaxMana);
            Mix(ref h, p.OverloadLocked);
            Mix(ref h, p.OverloadNext);
            Mix(ref h, p.FatigueCounter);
            MixBool(ref h, p.HeroPowerUsedThisTurn);
            MixBool(ref h, p.PassiveUsedThisTurn);
            Mix(ref h, p.StrongLuckCharges);
            Mix(ref h, p.NextTurnSpellCostPenalty);
            Mix(ref h, p.NextTurnMinionCostPenalty);
            Mix(ref h, p.CostPenaltyTurn);
            MixBool(ref h, p.HasLastChoice);
            MixStr(ref h, p.LastChoiceCardId);
            MixBool(ref h, p.SupportDetachedThisTurn);
            Mix(ref h, p.PendingEndTurnReturns.Count);
            for (int j = 0; j < p.PendingEndTurnReturns.Count; j++) Mix(ref h, p.PendingEndTurnReturns[j]);
            Mix(ref h, p.EvolutionsThisTurn);
            Mix(ref h, p.EvolutionsThisGame);
            Mix(ref h, p.PlayedTribesThisTurn.Count);
            for (int j = 0; j < p.PlayedTribesThisTurn.Count; j++) MixStr(ref h, p.PlayedTribesThisTurn[j]);
            Mix(ref h, p.PlayedTribesLastTurn.Count);
            for (int j = 0; j < p.PlayedTribesLastTurn.Count; j++) MixStr(ref h, p.PlayedTribesLastTurn[j]);
            MixBool(ref h, p.PlayedElementalThisTurn);
            MixBool(ref h, p.PlayedElementalLastTurn);
            Mix(ref h, p.TurnsStarted);
            MixBool(ref h, p.DragonMirrorUsedThisTurn);

            MixList(ref h, p.Deck);
            MixList(ref h, p.ExtraDeck);
            MixList(ref h, p.Hand);
            MixArray(ref h, p.MinionSlots);
            MixArray(ref h, p.SpellSlots);
            MixList(ref h, p.Graveyard);
            Mix(ref h, p.SpellsCastHistory.Count);
            for (int j = 0; j < p.SpellsCastHistory.Count; j++)
                MixStr(ref h, p.SpellsCastHistory[j]);
            Mix(ref h, p.RelicIds.Count);
            for (int j = 0; j < p.RelicIds.Count; j++)
                MixStr(ref h, p.RelicIds[j]);
            Mix(ref h, p.TriggeredOnceRelics.Count);
            for (int j = 0; j < p.TriggeredOnceRelics.Count; j++)
                MixStr(ref h, p.TriggeredOnceRelics[j]);
            Mix(ref h, p.StolenToCollectionCardIds.Count);
            for (int j = 0; j < p.StolenToCollectionCardIds.Count; j++)
                MixStr(ref h, p.StolenToCollectionCardIds[j]);
            Mix(ref h, p.Metrics.TurnsTaken);
            Mix(ref h, p.Metrics.MinionsPlayed);
            Mix(ref h, p.Metrics.SpellsPlayed);
            Mix(ref h, p.Metrics.TrapsTriggered);
            Mix(ref h, p.Metrics.FusionsSummoned);
            Mix(ref h, p.Metrics.DamageTaken);
            Mix(ref h, p.Metrics.DamageDealt);
            Mix(ref h, p.Metrics.OverkillDamage);
        }

        Mix(ref h, s.Entities.Count);
        for (int i = 0; i < s.Entities.Count; i++)
        {
            var e = s.Entities[i];
            Mix(ref h, e.Id);
            MixStr(ref h, e.CardId);
            Mix(ref h, e.OwnerSeat);
            Mix(ref h, (int)e.Zone);
            Mix(ref h, e.SlotIndex);
            Mix(ref h, e.BaseCost);
            Mix(ref h, e.BaseAtk);
            Mix(ref h, e.BaseHp);
            Mix(ref h, e.Damage);
            Mix(ref h, e.Armor);
            Mix(ref h, e.Durability);
            Mix(ref h, (int)e.Keywords);
            Mix(ref h, (int)e.InheritedKeywords);
            Mix(ref h, e.BaseMultiStrike);
            Mix(ref h, e.InheritedMultiStrike);
            MixBool(ref h, e.IsFrozen);
            MixBool(ref h, e.FrozenAfterExhausted);
            MixBool(ref h, e.SummonedThisTurn);
            Mix(ref h, e.AttacksThisTurn);
            MixBool(ref h, e.IsEchoCopy);
            MixBool(ref h, e.PaidBurst);
            MixBool(ref h, e.IsDestroyed);
            Mix(ref h, e.LastDestroyedBySeat);
            Mix(ref h, e.PlayOrder);
            Mix(ref h, e.PlacedTurnNumber);
            Mix(ref h, e.EquipmentId);
            Mix(ref h, e.AttachedToId);
            Mix(ref h, (int)e.AttachmentKind);
            MixBool(ref h, e.IsAttacking);
            MixList(ref h, e.SupportIds);
            Mix(ref h, e.InheritedCardIds.Count);
            foreach (var cardId in e.InheritedCardIds) MixStr(ref h, cardId);

            Mix(ref h, e.Enchantments.Count);
            for (int j = 0; j < e.Enchantments.Count; j++)
            {
                var enc = e.Enchantments[j];
                Mix(ref h, enc.Id);
                MixStr(ref h, enc.SourceCardId);
                Mix(ref h, enc.AtkDelta);
                Mix(ref h, enc.HpDelta);
                Mix(ref h, enc.CostDelta);
                Mix(ref h, (int)enc.GrantedKeywords);
                Mix(ref h, enc.MultiStrike);
                MixBool(ref h, enc.TemporaryThisTurn);
            }
        }

        MixBool(ref h, s.PendingChoice != null);
        if (s.PendingChoice != null)
        {
            Mix(ref h, (int)s.PendingChoice.Kind);
            Mix(ref h, s.PendingChoice.Seat);
            Mix(ref h, s.PendingChoice.SourceEntityId);
            MixStr(ref h, s.PendingChoice.SourceCardId);
            Mix(ref h, s.PendingChoice.TargetEntityId);
            Mix(ref h, s.PendingChoice.RolledOptionIndex);
            MixBool(ref h, s.PendingChoice.IsRerolled);
            MixStr(ref h, s.PendingChoice.JoustScriptName);
            Mix(ref h, s.PendingChoice.JoustMyCost);
            Mix(ref h, s.PendingChoice.JoustEnemyCost);
            MixBool(ref h, s.PendingChoice.JoustWon);
            Mix(ref h, (int)s.PendingChoice.DiscoverAction);
            MixStr(ref h, JsonSerializer.Serialize(s.PendingChoice.DiscoverDefinition, CardDatabase.JsonOptions));
            MixBool(ref h, s.PendingChoice.DiscoverAddsToCollection);
            Mix(ref h, (int)s.PendingChoice.GiveKeywords);
            Mix(ref h, s.PendingChoice.PreferredSlot);
            MixList(ref h, s.PendingChoice.OptionEntityIds);
            Mix(ref h, s.PendingChoice.OptionLabels.Count);
            for (int i = 0; i < s.PendingChoice.OptionLabels.Count; i++)
                MixStr(ref h, s.PendingChoice.OptionLabels[i]);
            Mix(ref h, s.PendingChoice.OptionCardIds.Count);
            for (int i = 0; i < s.PendingChoice.OptionCardIds.Count; i++)
                MixStr(ref h, s.PendingChoice.OptionCardIds[i]);
        }

        Mix(ref h, s.ActionQueue.Count);
        for (int i = 0; i < s.ActionQueue.Count; i++)
        {
            var qa = s.ActionQueue[i];
            Mix(ref h, (int)qa.Action.Op);
            MixStr(ref h, JsonSerializer.Serialize(qa.Action, CardDatabase.JsonOptions));
            Mix(ref h, qa.OwnerSeat);
            Mix(ref h, qa.SourceEntityId);
            MixStr(ref h, qa.SourceCardId);
            Mix(ref h, qa.ChosenTargetId);
            Mix(ref h, qa.DrawnEntityId);
            Mix(ref h, qa.PreferredSlot);
            Mix(ref h, qa.AttackerAttackVar);
        }

        Mix(ref h, s.DeadMinionCardIds.Count);
        for (int i = 0; i < s.DeadMinionCardIds.Count; i++)
            MixStr(ref h, s.DeadMinionCardIds[i]);

        return h;
    }

    private static void MixByte(ref ulong h, byte b)
    {
        h ^= b;
        h *= Prime;
    }

    private static void Mix(ref ulong h, int v)
    {
        uint u = (uint)v;
        MixByte(ref h, (byte)(u & 0xFF));
        MixByte(ref h, (byte)((u >> 8) & 0xFF));
        MixByte(ref h, (byte)((u >> 16) & 0xFF));
        MixByte(ref h, (byte)((u >> 24) & 0xFF));
    }

    private static void MixBool(ref ulong h, bool b) => MixByte(ref h, b ? (byte)1 : (byte)0);

    private static void MixStr(ref ulong h, string s)
    {
        Mix(ref h, s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            ushort c = s[i];
            MixByte(ref h, (byte)(c & 0xFF));
            MixByte(ref h, (byte)(c >> 8));
        }
    }

    private static void MixList(ref ulong h, IReadOnlyList<int> list)
    {
        Mix(ref h, list.Count);
        for (int i = 0; i < list.Count; i++) Mix(ref h, list[i]);
    }

    private static void MixArray(ref ulong h, int[] arr)
    {
        Mix(ref h, arr.Length);
        for (int i = 0; i < arr.Length; i++) Mix(ref h, arr[i]);
    }
}
