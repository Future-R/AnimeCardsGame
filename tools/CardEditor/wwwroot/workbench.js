// 卡组编辑 & AI 压测平衡分析前端模块（与 index.html 共享 cards / meta）
let wbHeroes = [];
let wbDecks = [];
let wbActiveDeckIdx = 0;
let wbStressDecksSelected = new Set();
let wbLastReport = null;
let wbSortKey = 'playedWinRate';
let wbSortAsc = false;
let wbInitialized = false;

function switchWorkbenchTab(tab) {
  const tabs = ['cards', 'decks', 'stress', 'packs', 'stages', 'heroes', 'relics', 'dp'];
  for (const t of tabs) {
    const cap = t.charAt(0).toUpperCase() + t.slice(1);
    const pane = document.getElementById('pane' + cap);
    const btn = document.getElementById('tabBtn' + cap);
    if (pane) pane.classList.toggle('active', t === tab);
    if (btn) btn.classList.toggle('active', t === tab);
  }
  document.getElementById('cardTopActions').style.display = tab === 'cards' ? '' : 'none';
  document.getElementById('deckTopActions').style.display = tab === 'decks' ? '' : 'none';
  document.getElementById('stressTopActions').style.display = tab === 'stress' ? '' : 'none';
  const pAct = document.getElementById('packsTopActions');
  const sAct = document.getElementById('stagesTopActions');
  if (pAct) pAct.style.display = tab === 'packs' ? '' : 'none';
  if (sAct) sAct.style.display = tab === 'stages' ? '' : 'none';

  if ((tab === 'decks' || tab === 'stress') && !wbInitialized) {
    wbInit();
  } else if (tab === 'decks') {
    wbRenderPool();
    wbRenderActiveDeck();
  } else if (tab === 'stress') {
    wbRenderStressDeckSelectors();
  } else if (tab === 'cards') {
    // 回到卡牌编辑时刷新补充包引用统计（可能刚在肉鸽页改过卡池）
    if (typeof loadCardPackRefs === 'function') loadCardPackRefs();
  } else if (tab === 'packs' || tab === 'stages' || tab === 'heroes' || tab === 'relics' || tab === 'dp') {
    if (typeof rgOnTabOpen === 'function') rgOnTabOpen(tab);
  }
}

async function wbInit() {
  wbInitialized = true;
  const [heroesRes, decksRes] = await Promise.all([
    fetch('/api/heroes').then(r => r.json()),
    fetch('/api/decks').then(r => r.json()),
  ]);
  wbHeroes = heroesRes || [];
  wbDecks = (decksRes || []).map(x => x.deck);
  wbStressDecksSelected = new Set(wbDecks.map((_, i) => i));

  // 填充种族与英雄下拉框
  const tribeSel = document.getElementById('wbPoolTribe');
  tribeSel.innerHTML = '<option value="">全部种族</option>' +
    (meta?.tribes || []).map(t => `<option value="${t.key}">${t.label}</option>`).join('');

  const heroSel = document.getElementById('wbDeckHero');
  heroSel.innerHTML = wbHeroes.map(h => `<option value="${h.id}">${h.name} (${h.heroPower?.name || ''})</option>`).join('');

  wbActiveDeckIdx = 0;
  wbRenderDeckList();
  wbRenderPool();
  wbRenderActiveDeck();
  wbRenderStressDeckSelectors();
}

function wbShowDeckMsg(msg, ok) {
  const el = document.getElementById('deckMsgBox');
  el.textContent = msg;
  el.className = 'msg-box ' + (ok ? 'msg-ok' : 'msg-err');
}

function wbHeroName(heroId) {
  return wbHeroes.find(h => h.id === heroId)?.name || heroId;
}

function wbGetCard(id) {
  return cards.find(c => c.id === id);
}

function wbIsFusion(c) {
  return (c.fusionMaterials && c.fusionMaterials.length > 0) || (c.fusionRules && c.fusionRules.length > 0);
}

function wbRenderDeckList() {
  const list = document.getElementById('wbDeckList');
  list.innerHTML = '';
  wbDecks.forEach((d, idx) => {
    const item = document.createElement('div');
    item.className = 'card-item' + (idx === wbActiveDeckIdx ? ' active' : '');
    const mainOk = d.cardIds.length === 30;
    item.innerHTML = `
      <div class="card-meta">
        <div class="card-meta-top">${d.name}</div>
        <div class="card-meta-sub">${wbHeroName(d.heroId)} · 主 <span style="color:${mainOk ? '#34d399' : '#fb7185'}">${d.cardIds.length}/30</span> · 额 ${d.extraCardIds.length}/10</div>
      </div>`;
    item.onclick = () => {
      wbActiveDeckIdx = idx;
      wbRenderDeckList();
      wbRenderPool();
      wbRenderActiveDeck();
    };
    list.appendChild(item);
  });
}

function wbRenderPool() {
  const grid = document.getElementById('wbPoolGrid');
  if (!grid || wbDecks.length === 0) return;
  const deck = wbDecks[wbActiveDeckIdx];
  const q = (document.getElementById('wbPoolSearch').value || '').trim().toLowerCase();
  const kind = document.getElementById('wbPoolKind').value;
  const tribe = document.getElementById('wbPoolTribe').value;
  const costVal = document.getElementById('wbPoolCost').value;

  const counts = {};
  for (const id of deck.cardIds) counts[id] = (counts[id] || 0) + 1;
  for (const id of deck.extraCardIds) counts[id] = (counts[id] || 0) + 1;

  const filtered = cards.filter(c => {
    if (!c.collectible) return false;
    const isFus = wbIsFusion(c);
    if (kind === 'Fusion' && !isFus) return false;
    if (kind === 'Minion' && (c.type !== 'Minion' || isFus)) return false;
    if (kind === 'Spell' && c.type !== 'Spell') return false;
    if (tribe && !(c.tribes || []).includes(tribe)) return false;
    if (costVal !== '') {
      const cv = parseInt(costVal, 10);
      if (cv === 7 ? c.cost < 7 : c.cost !== cv) return false;
    }
    if (q && !(c.name.toLowerCase().includes(q) || c.id.toLowerCase().includes(q) || (c.text || '').toLowerCase().includes(q) || cardTribeSearchText(c).includes(q))) return false;
    return true;
  }).sort((a, b) => a.cost - b.cost || a.id.localeCompare(b.id));

  grid.innerHTML = '';
  for (const c of filtered) {
    const cnt = counts[c.id] || 0;
    const max = c.rarity === 'Legendary' ? 1 : 2;
    const isFus = wbIsFusion(c);
    const div = document.createElement('div');
    div.className = 'pool-card' + (cnt > 0 ? ' in-deck' : '');
    div.title = `${c.name}（${c.cost}费 ${c.rarity}）\n${c.text || '无效果'}\n左键 +1 / 右键 -1`;
    div.innerHTML = `
      <span class="pool-cost">${c.cost}</span>
      ${cnt > 0 ? `<span class="pool-badge">${cnt}/${max}</span>` : ''}
      <img src="/api/art/${encodeURIComponent(c.id)}" onerror="this.style.opacity=0.2" />
      <div style="font-weight:800;font-size:13px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;">${c.name}</div>
      <div style="font-size:11px;color:var(--muted);">${isFus ? '额外融合' : c.type === 'Minion' ? `${c.attack}/${c.health}` : (c.spellKind === 'Trap' ? '陷阱' : c.spellKind === 'Amulet' ? `护符${c.durability}` : '法术')}</div>`;
    div.onclick = () => wbAddCardToDeck(c);
    div.oncontextmenu = (e) => { e.preventDefault(); wbRemoveCardFromDeck(c.id, isFus); };
    grid.appendChild(div);
  }
}

function wbAddCardToDeck(c) {
  const deck = wbDecks[wbActiveDeckIdx];
  if (!deck) return;
  const isFus = wbIsFusion(c);
  const zone = isFus ? deck.extraCardIds : deck.cardIds;
  const limit = isFus ? 10 : 30;
  const maxCopy = c.rarity === 'Legendary' ? 1 : 2;
  const cur = zone.filter(id => id === c.id).length;
  if (cur >= maxCopy) { wbShowDeckMsg(`「${c.name}」最多携带 ${maxCopy} 张`, false); return; }
  if (zone.length >= limit) { wbShowDeckMsg(`${isFus ? '额外卡组' : '主卡组'}已满（${limit} 张）`, false); return; }
  zone.push(c.id);
  wbRenderDeckList();
  wbRenderPool();
  wbRenderActiveDeck();
}

function wbRemoveCardFromDeck(cardId, isExtra) {
  const deck = wbDecks[wbActiveDeckIdx];
  if (!deck) return;
  const zone = isExtra ? deck.extraCardIds : deck.cardIds;
  const idx = zone.lastIndexOf(cardId);
  if (idx >= 0) {
    zone.splice(idx, 1);
    wbRenderDeckList();
    wbRenderPool();
    wbRenderActiveDeck();
  }
}

function wbUpdateDeckMeta() {
  const deck = wbDecks[wbActiveDeckIdx];
  if (!deck) return;
  deck.name = document.getElementById('wbDeckName').value;
  deck.heroId = document.getElementById('wbDeckHero').value;
  wbRenderDeckList();
}

function wbRenderActiveDeck() {
  const deck = wbDecks[wbActiveDeckIdx];
  if (!deck) return;
  document.getElementById('wbDeckName').value = deck.name;
  document.getElementById('wbDeckHero').value = deck.heroId;
  document.getElementById('wbDeckCounts').textContent = `主卡组 ${deck.cardIds.length}/30 · 额外 ${deck.extraCardIds.length}/10`;

  const errs = [];
  if (deck.cardIds.length !== 30) errs.push(`主卡组需恰好 30 张（当前 ${deck.cardIds.length}）`);
  if (deck.extraCardIds.length > 10) errs.push(`额外卡组最多 10 张`);
  document.getElementById('wbDeckValidation').textContent = errs.join('；');

  // 法力曲线（0..7+）
  const buckets = [0, 0, 0, 0, 0, 0, 0, 0];
  let minions = 0, spells = 0, traps = 0, amulets = 0;
  const tribeCounts = {};
  for (const id of deck.cardIds) {
    const c = wbGetCard(id);
    if (!c) continue;
    buckets[Math.min(7, Math.max(0, c.cost))]++;
    if (c.type === 'Minion') minions++;
    else if (c.spellKind === 'Trap') traps++;
    else if (c.spellKind === 'Amulet') amulets++;
    else spells++;
    for (const t of (c.tribes || [])) tribeCounts[t] = (tribeCounts[t] || 0) + 1;
  }
  const maxB = Math.max(1, ...buckets);
  const curveEl = document.getElementById('wbManaCurve');
  curveEl.innerHTML = buckets.map((cnt, i) => `
    <div class="curve-col">
      <div class="curve-cnt">${cnt || ''}</div>
      <div class="curve-bar" style="height:${Math.round((cnt / maxB) * 52)}px;"></div>
      <div class="curve-lbl">${i === 7 ? '7+' : i}</div>
    </div>`).join('');

  const topTribes = Object.entries(tribeCounts)
    .sort((a, b) => b[1] - a[1]).slice(0, 4)
    .map(([k, v]) => `${(meta?.tribes?.find(t => t.key === k)?.label || k)}×${v}`).join(' · ');
  document.getElementById('wbDeckBreakdown').textContent =
    `随从 ${minions} · 法术 ${spells} · 陷阱 ${traps} · 护符 ${amulets}` + (topTribes ? ` | ${topTribes}` : '');

  // 卡组清单（点击减一张）
  const listEl = document.getElementById('wbActiveDeckCards');
  listEl.innerHTML = '';

  const renderSection = (title, ids, isExtra) => {
    const hdr = document.createElement('div');
    hdr.style.cssText = 'font-size:12px;font-weight:900;color:var(--yellow);padding:6px 4px 2px;';
    hdr.textContent = title;
    listEl.appendChild(hdr);
    const grouped = new Map();
    for (const id of ids) grouped.set(id, (grouped.get(id) || 0) + 1);
    const rows = Array.from(grouped.entries())
      .map(([id, cnt]) => ({ id, cnt, card: wbGetCard(id) }))
      .filter(x => x.card)
      .sort((a, b) => a.card.cost - b.card.cost || a.id.localeCompare(b.id));
    for (const r of rows) {
      const row = document.createElement('div');
      row.className = 'card-item';
      row.style.padding = '5px 8px';
      row.innerHTML = `
        <span class="cost-dot">${r.card.cost}</span>
        <div class="card-meta"><div class="card-meta-top">${r.card.name}</div></div>
        <span style="font-weight:900;color:var(--yellow);">×${r.cnt}</span>`;
      row.title = '点击移除 1 张';
      row.onclick = () => wbRemoveCardFromDeck(r.id, isExtra);
      listEl.appendChild(row);
    }
  };
  renderSection(`主卡组（${deck.cardIds.length}）`, deck.cardIds, false);
  if (deck.extraCardIds.length > 0) renderSection(`额外卡组（${deck.extraCardIds.length}）`, deck.extraCardIds, true);
}

function wbCreateNewDeck() {
  const heroId = wbHeroes[0]?.id || 'H-KAIBA';
  wbDecks.push({ name: `自定义卡组 ${wbDecks.length + 1}`, heroId, cardIds: [], extraCardIds: [] });
  wbActiveDeckIdx = wbDecks.length - 1;
  wbStressDecksSelected.add(wbActiveDeckIdx);
  wbRenderDeckList();
  wbRenderPool();
  wbRenderActiveDeck();
  wbRenderStressDeckSelectors();
}

function wbDeleteActiveDeck() {
  if (wbDecks.length <= 1) { wbShowDeckMsg('至少保留 1 套卡组', false); return; }
  if (!confirm(`确定删除卡组「${wbDecks[wbActiveDeckIdx].name}」？`)) return;
  wbDecks.splice(wbActiveDeckIdx, 1);
  wbActiveDeckIdx = Math.max(0, wbActiveDeckIdx - 1);
  wbStressDecksSelected = new Set(wbDecks.map((_, i) => i));
  wbRenderDeckList();
  wbRenderPool();
  wbRenderActiveDeck();
  wbRenderStressDeckSelectors();
}

async function wbSaveAllDecks() {
  const resp = await fetch('/api/decks', {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(wbDecks)
  });
  const data = await resp.json();
  if (!resp.ok) {
    wbShowDeckMsg('保存校验未通过：\n' + (data.errors || []).join('\n'), false);
    return;
  }
  wbShowDeckMsg(`✅ 已保存 ${data.count} 套卡组到 godot/data/starter_decks.json！`, true);
  wbRenderStressDeckSelectors();
}

async function wbResetStarterDecks() {
  if (!confirm('确定将所有预组重置为默认官方配置？')) return;
  await fetch('/api/decks/reset', { method: 'POST' });
  wbInitialized = false;
  await wbInit();
  wbShowDeckMsg('已恢复默认官方预组卡组。', true);
}

async function wbCopyDeckCode() {
  const decksRes = await fetch('/api/decks').then(r => r.json());
  const found = decksRes[wbActiveDeckIdx];
  if (found?.code) {
    await navigator.clipboard.writeText(found.code);
    wbShowDeckMsg('✅ 已复制该卡组 Base64 卡组码到剪贴板（请先保存以同步最新修改）', true);
  }
}

async function wbImportDeckCode() {
  const code = prompt('粘贴 Base64 卡组码（ACG1|...）：');
  if (!code) return;
  const resp = await fetch('/api/decks/decode', {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ code })
  });
  const data = await resp.json();
  if (!resp.ok) { wbShowDeckMsg(data.error || '导入失败', false); return; }
  wbDecks.push(data.deck);
  wbActiveDeckIdx = wbDecks.length - 1;
  wbStressDecksSelected.add(wbActiveDeckIdx);
  wbRenderDeckList();
  wbRenderPool();
  wbRenderActiveDeck();
  wbShowDeckMsg(`✅ 已导入卡组「${data.deck.name}」，记得点击「保存全部卡组到游戏」。`, true);
}

// ==================== 压测与平衡分析 ====================

function wbRenderStressDeckSelectors() {
  const chips = document.getElementById('stDeckChips');
  if (!chips) return;
  chips.innerHTML = '';
  wbDecks.forEach((d, idx) => {
    const ch = document.createElement('div');
    ch.className = 'chip' + (wbStressDecksSelected.has(idx) ? ' on' : '');
    ch.textContent = `${d.name} (${wbHeroName(d.heroId)})`;
    ch.onclick = () => {
      if (wbStressDecksSelected.has(idx)) wbStressDecksSelected.delete(idx);
      else wbStressDecksSelected.add(idx);
      wbRenderStressDeckSelectors();
    };
    chips.appendChild(ch);
  });

  const optsHtml = wbDecks.map((d, idx) => `<option value="${idx}">${d.name} (${wbHeroName(d.heroId)})</option>`).join('');
  const selA = document.getElementById('stDeckA');
  const selB = document.getElementById('stDeckB');
  const prevA = selA.value, prevB = selB.value;
  selA.innerHTML = optsHtml;
  selB.innerHTML = optsHtml;
  selA.value = prevA || '0';
  selB.value = prevB || String(Math.min(1, wbDecks.length - 1));
}

function wbToggleStressMode() {
  const mode = document.getElementById('stMode').value;
  document.getElementById('stRoundRobinWrap').style.display = mode === 'round_robin' ? '' : 'none';
  document.getElementById('stMatchupWrap').style.display = mode === 'matchup' ? '' : 'none';
}

async function wbRunStressTest() {
  const btn1 = document.getElementById('btnRunStress');
  const btn2 = document.getElementById('btnRunStressTop');
  const status = document.getElementById('wbStressStatus');
  btn1.disabled = true; btn2.disabled = true;
  status.textContent = '⏳ 正在多线程运行 AI 对弈压测，请稍候...';

  const mode = document.getElementById('stMode').value;
  const payload = {
    mode,
    deckIndices: Array.from(wbStressDecksSelected),
    deckAIndex: parseInt(document.getElementById('stDeckA').value || '0', 10),
    deckBIndex: parseInt(document.getElementById('stDeckB').value || '1', 10),
    gamesPerPair: parseInt(document.getElementById('stGamesPerPair').value || '40', 10),
    seed: parseInt(document.getElementById('stSeed').value || '20261128', 10),
  };

  try {
    const resp = await fetch('/api/stress-test', {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(payload)
    });
    const report = await resp.json();
    if (!resp.ok) {
      status.textContent = '❌ 压测失败：' + (report.error || '未知错误');
      return;
    }
    wbLastReport = report;
    const gps = report.elapsedMs > 0 ? Math.round(report.totalGames * 1000 / report.elapsedMs) : report.totalGames;
    status.textContent = `✅ 完成 ${report.totalGames} 局，耗时 ${report.elapsedMs}ms（${gps} 局/秒）`;
    wbRenderStressReport(report);
  } catch (e) {
    status.textContent = '❌ 请求异常：' + e.message;
  } finally {
    btn1.disabled = false; btn2.disabled = false;
  }
}

function wbWrClass(wr) {
  return wr >= 56 ? 'wr-high' : wr <= 44 ? 'wr-low' : 'wr-mid';
}

function wbRenderStressReport(r) {
  document.getElementById('wbStressResults').style.display = 'flex';
  const gps = r.elapsedMs > 0 ? Math.round(r.totalGames * 1000 / r.elapsedMs) : r.totalGames;

  document.getElementById('wbStressKpis').innerHTML = `
    <div class="kpi-card"><div class="kpi-label">总对局 / 速度</div><div class="kpi-val">${r.totalGames} <span style="font-size:13px;color:var(--muted);">(${gps}/s)</span></div></div>
    <div class="kpi-card"><div class="kpi-label">崩溃 / 异常数</div><div class="kpi-val ${r.errors === 0 ? 'ok' : 'bad'}">${r.errors}</div></div>
    <div class="kpi-card"><div class="kpi-label">确定性哈希校验</div><div class="kpi-val ${r.determinismPassed ? 'ok' : 'bad'}">${r.determinismPassed ? 'PASS' : 'FAIL'}</div></div>
    <div class="kpi-card"><div class="kpi-label">先手 vs 后手胜率</div><div class="kpi-val cyan">${r.firstPlayerWinRate}% / ${r.secondPlayerWinRate}%</div></div>
    <div class="kpi-card"><div class="kpi-label">平均回合数</div><div class="kpi-val">${r.avgTurns}</div></div>
    <div class="kpi-card"><div class="kpi-label">平局 / 超时</div><div class="kpi-val ${r.drawsOrTimeouts === 0 ? 'ok' : ''}">${r.drawsOrTimeouts}</div></div>
  `;

  document.getElementById('wbDeckStatsTable').innerHTML = `
    <thead><tr><th>卡组</th><th>英雄</th><th>胜率</th><th>先手</th><th>后手</th><th>场均回合</th><th>技能/局</th><th>融合/局</th></tr></thead>
    <tbody>
      ${r.decks.map(d => `<tr>
        <td><b>${d.name}</b></td>
        <td>${d.heroName}</td>
        <td class="${wbWrClass(d.winRate)}">${d.winRate}% (${d.wins}-${d.losses})</td>
        <td>${d.firstWinRate}%</td>
        <td>${d.secondWinRate}%</td>
        <td>${d.avgTurns}</td>
        <td>${d.avgHeroPowersPerGame}</td>
        <td>${d.avgFusionsPerGame}</td>
      </tr>`).join('')}
    </tbody>`;

  document.getElementById('wbMatchupTable').innerHTML = `
    <thead><tr><th>对阵</th><th>胜负 (A-B-平)</th><th>A 胜率</th><th>平均回合</th></tr></thead>
    <tbody>
      ${r.matchups.map(m => `<tr>
        <td><b>${m.deckAName}</b> vs <b>${m.deckBName}</b></td>
        <td>${m.deckAWins} - ${m.deckBWins} - ${m.draws}</td>
        <td class="${wbWrClass(m.deckAWinRate)}">${m.deckAWinRate}%</td>
        <td>${m.avgTurns}</td>
      </tr>`).join('')}
    </tbody>`;

  wbRenderCardTelemetry();
}

function wbSortTelemetry(key) {
  if (wbSortKey === key) wbSortAsc = !wbSortAsc;
  else { wbSortKey = key; wbSortAsc = false; }
  wbRenderCardTelemetry();
}

const WB_RARITY_META = {
  Common:    { label: '普通', rank: 0, color: '#94A3B8', bg: 'rgba(148,163,184,0.16)', border: '#64748B' },
  Rare:      { label: '稀有', rank: 1, color: '#38BDF8', bg: 'rgba(0,168,255,0.16)',   border: '#00A8FF' },
  Epic:      { label: '史诗', rank: 2, color: '#E879F9', bg: 'rgba(217,70,239,0.16)',  border: '#D946EF' },
  Legendary: { label: '传说', rank: 3, color: '#FBBF24', bg: 'rgba(255,184,0,0.18)',   border: '#FFB800' },
};

function wbRarityBadgeHtml(rarity) {
  const m = WB_RARITY_META[rarity] || WB_RARITY_META.Common;
  return `<span style="display:inline-block;padding:2px 8px;border-radius:999px;font-weight:800;font-size:11px;color:${m.color};background:${m.bg};border:1px solid ${m.border};">${m.label}</span>`;
}

function wbRenderCardTelemetry() {
  if (!wbLastReport) return;
  const q = (document.getElementById('stCardFilter').value || '').trim().toLowerCase();
  const rows = wbLastReport.cards.filter(c => {
    if (!q) return true;
    const rMeta = WB_RARITY_META[c.rarity] || WB_RARITY_META.Common;
    return c.name.toLowerCase().includes(q)
      || c.type.toLowerCase().includes(q)
      || cardTribeSearchText(c).includes(q)
      || (c.rarity || '').toLowerCase().includes(q)
      || rMeta.label.includes(q);
  }).slice().sort((a, b) => {
    if (wbSortKey === 'rarity') {
      const ra = (WB_RARITY_META[a.rarity] || WB_RARITY_META.Common).rank;
      const rb = (WB_RARITY_META[b.rarity] || WB_RARITY_META.Common).rank;
      return wbSortAsc ? ra - rb : rb - ra;
    }
    const va = a[wbSortKey], vb = b[wbSortKey];
    if (typeof va === 'string') return wbSortAsc ? va.localeCompare(vb) : vb.localeCompare(va);
    return wbSortAsc ? va - vb : vb - va;
  });

  const arrow = k => wbSortKey === k ? (wbSortAsc ? ' ▲' : ' ▼') : '';
  document.getElementById('wbCardTelemetryTable').innerHTML = `
    <thead><tr>
      <th onclick="wbSortTelemetry('name')">卡牌${arrow('name')}</th>
      <th onclick="wbSortTelemetry('rarity')">稀有度${arrow('rarity')}</th>
      <th onclick="wbSortTelemetry('cost')">费用${arrow('cost')}</th>
      <th onclick="wbSortTelemetry('type')">类型${arrow('type')}</th>
      <th onclick="wbSortTelemetry('tribes')">标签${arrow('tribes')}</th>
      <th onclick="wbSortTelemetry('drawnGames')">抽到局数${arrow('drawnGames')}</th>
      <th onclick="wbSortTelemetry('playedGames')">打出局数${arrow('playedGames')}</th>
      <th onclick="wbSortTelemetry('playRateWhenDrawn')">打出率${arrow('playRateWhenDrawn')}</th>
      <th onclick="wbSortTelemetry('drawnWinRate')">抽到胜率${arrow('drawnWinRate')}</th>
      <th onclick="wbSortTelemetry('playedWinRate')">打出胜率${arrow('playedWinRate')}</th>
      <th onclick="wbSortTelemetry('avgTurnPlayed')">平均打出回合${arrow('avgTurnPlayed')}</th>
    </tr></thead>
    <tbody>
      ${rows.map(c => `<tr>
        <td><b>${c.name}</b> <span style="color:var(--muted);font-size:11px;">${c.cardId}</span></td>
        <td>${wbRarityBadgeHtml(c.rarity)}</td>
        <td>${c.cost}</td>
        <td>${c.type}</td>
        <td>${c.tribes || '-'}</td>
        <td>${c.isFusion ? '额外' : c.drawnGames}</td>
        <td>${c.playedGames} <span style="color:var(--muted);font-size:11px;">(${c.totalPlays}次)</span></td>
        <td>${c.playRateWhenDrawn}%</td>
        <td class="${c.isFusion ? '' : wbWrClass(c.drawnWinRate)}">${c.isFusion ? '-' : c.drawnWinRate + '%'}</td>
        <td class="${c.playedGames > 0 ? wbWrClass(c.playedWinRate) : ''}">${c.playedGames > 0 ? c.playedWinRate + '%' : '-'}</td>
        <td>${c.playedGames > 0 ? c.avgTurnPlayed : '-'}</td>
      </tr>`).join('')}
    </tbody>`;
}
