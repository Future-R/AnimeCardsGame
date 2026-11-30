// 肉鸽补充包编辑器 & 8 关 24 敌人关卡编辑器前端逻辑
let rgLoaded = false;
let rgRelics = [];
let rgPacks = [];
let rgEnemies = [];
let rgPackCovers = [];
let rgActivePackIdx = 0;
let rgActiveEnemyIdx = 0;

const RG_RARITY_ZH = { Common: '普通', Rare: '稀有', Epic: '史诗', Legendary: '传说', Mythic: '神话' };
const RG_RARITY_COL = { Common: '#94a3b8', Rare: '#38bdf8', Epic: '#c084fc', Legendary: '#facc15', Mythic: '#fb7185' };
const RG_KIND_ZH = { Character: '角色包', Enemy: '敌人包', Shop: '牌店包' };

async function rgOnTabOpen(tab) {
  if (!rgLoaded) {
    await rgLoadAll();
  }
  if (tab === 'packs') {
    rgRenderPackList();
    rgLoadPackForm();
  } else if (tab === 'stages') {
    rgRenderEnemyList();
    rgLoadEnemyForm();
  }
}

async function rgLoadAll() {
  const [data, heroesRes] = await Promise.all([
    fetch('/api/rogue/all').then(r => r.json()),
    wbHeroes.length ? Promise.resolve(wbHeroes) : fetch('/api/heroes').then(r => r.json()),
  ]);
  if (!wbHeroes.length) wbHeroes = heroesRes || [];
  rgRelics = data.relics || [];
  rgPacks = data.packs || [];
  rgEnemies = data.enemies || [];
  rgPackCovers = data.packCovers || [];
  rgLoaded = true;
  rgRefreshCoverOptions();
  rgRefreshEnemyDropdowns();
}

function rgShowMsg(boxId, text, ok) {
  const el = document.getElementById(boxId);
  if (!el) return;
  el.textContent = text;
  el.className = 'msg-box ' + (ok ? 'msg-ok' : 'msg-err');
}

function rgCoverUrl(resPath) {
  if (!resPath) return '';
  if (resPath.startsWith('res://assets/cards/')) {
    const matched = cards.find(c => c.art === resPath);
    if (matched) return '/api/art/' + encodeURIComponent(matched.id);
    const stem = resPath.split('/').pop().replace(/\.[^.]+$/, '');
    return '/api/art/' + encodeURIComponent(stem);
  }
  const name = resPath.split('/').pop();
  return '/api/pack-cover/' + encodeURIComponent(name);
}

function rgRefreshCoverOptions() {
  const sel = document.getElementById('rgPackCoverSelect');
  if (!sel) return;
  sel.innerHTML = rgPackCovers.map(p => {
    let label = p.split('/').pop();
    if (p.startsWith('res://assets/cards/')) {
      const c = cards.find(x => x.art === p);
      label = c ? `卡图：${c.name} (${c.id})` : `卡图：${label}`;
    }
    return `<option value="${p}">${label}</option>`;
  }).join('');
}

function rgRefreshCardCoverOptions() {
  const sel = document.getElementById('rgPackCardCoverSelect');
  const p = rgPacks[rgActivePackIdx];
  if (!sel || !p) return;
  const poolCards = p.cardIds
    .map(id => cards.find(c => c.id === id))
    .filter(c => c && c.art)
    .sort((a, b) => a.cost - b.cost || a.id.localeCompare(b.id));
  sel.innerHTML = '<option value="">从卡池选择某张卡设为封面...</option>' +
    poolCards.map(c => {
      const selected = p.coverArt === c.art ? ' selected' : '';
      return `<option value="${c.art}"${selected}>[${c.cost}] ${c.name} (${RG_RARITY_ZH[c.rarity] || c.rarity})</option>`;
    }).join('');
}

function rgSetPackCoverFromCard(card) {
  const p = rgPacks[rgActivePackIdx];
  if (!p || !card || !card.art) return;
  p.coverArt = card.art;
  if (!rgPackCovers.includes(p.coverArt)) {
    rgPackCovers.push(p.coverArt);
    rgRefreshCoverOptions();
  }
  const coverSel = document.getElementById('rgPackCoverSelect');
  if (coverSel) coverSel.value = p.coverArt;
  rgRefreshCardCoverOptions();
  rgUpdatePackPreview();
  rgRenderPackIncludedList();
  rgRenderPackList();
  rgShowMsg('rgPackMsgBox', `已将「${card.name}」卡图设为当前补充包封面，记得点击顶部「保存全部补充包」。`, true);
}

function rgOnCardCoverSelect() {
  const sel = document.getElementById('rgPackCardCoverSelect');
  if (!sel || !sel.value) return;
  const card = cards.find(c => c.art === sel.value);
  if (card) rgSetPackCoverFromCard(card);
}

function rgRefreshEnemyDropdowns() {
  const hSel = document.getElementById('rgEnHeroId');
  if (hSel) hSel.innerHTML = wbHeroes.map(h => `<option value="${h.id}">${h.name} (${h.id})</option>`).join('');
  const pSel = document.getElementById('rgEnPackId');
  if (pSel) {
    pSel.innerHTML = '<option value="">无掉落敌人包</option>' +
      rgPacks.map(p => `<option value="${p.id}">[${RG_KIND_ZH[p.kind] || p.kind}] ${p.name} (${p.id})</option>`).join('');
  }
}

// ==================== 补充包编辑 ====================

function rgRenderPackList() {
  const list = document.getElementById('rgPackList');
  if (!list) return;
  const kindFilter = document.getElementById('rgPackKindFilter').value;
  const q = (document.getElementById('rgPackSearch').value || '').trim().toLowerCase();
  list.innerHTML = '';

  rgPacks.forEach((p, idx) => {
    if (kindFilter && p.kind !== kindFilter) return;
    if (q && !(p.id.toLowerCase().includes(q) || p.name.toLowerCase().includes(q))) return;

    const div = document.createElement('div');
    div.className = 'card-item' + (idx === rgActivePackIdx ? ' active' : '');
    div.innerHTML = `
      <img class="card-thumb" style="width:32px;height:56px;object-fit:cover;" src="${rgCoverUrl(p.coverArt)}" onerror="this.style.opacity=0.2" />
      <div class="card-meta">
        <div class="card-meta-top">${p.name}</div>
        <div class="card-meta-sub">${RG_KIND_ZH[p.kind] || p.kind} · ${p.cardIds.length} 张 · ${p.price} DP</div>
      </div>`;
    div.onclick = () => {
      rgActivePackIdx = idx;
      rgRenderPackList();
      rgLoadPackForm();
    };
    list.appendChild(div);
  });
}

function rgLoadPackForm() {
  const p = rgPacks[rgActivePackIdx];
  if (!p) return;
  document.getElementById('rgPackId').value = p.id || '';
  document.getElementById('rgPackName').value = p.name || '';
  document.getElementById('rgPackKind').value = p.kind || 'Shop';
  document.getElementById('rgPackPrice').value = p.price ?? 120;
  document.getElementById('rgPackCardsPerPack').value = p.cardsPerPack ?? 5;
  document.getElementById('rgPackAccent').value = p.accentColor || '#00D8FF';
  document.getElementById('rgPackDesc').value = p.description || '';
  const coverSel = document.getElementById('rgPackCoverSelect');
  if (p.coverArt && !rgPackCovers.includes(p.coverArt)) {
    rgPackCovers.push(p.coverArt);
    rgRefreshCoverOptions();
  }
  coverSel.value = p.coverArt || rgPackCovers[0] || '';
  rgRefreshCardCoverOptions();
  rgUpdatePackPreview();
  rgRenderPackCardPicker();
  rgRenderPackIncludedList();
}

function rgSyncPackForm() {
  const p = rgPacks[rgActivePackIdx];
  if (!p) return;
  p.id = document.getElementById('rgPackId').value.trim();
  p.name = document.getElementById('rgPackName').value.trim();
  p.kind = document.getElementById('rgPackKind').value;
  p.price = parseInt(document.getElementById('rgPackPrice').value || '120', 10);
  p.cardsPerPack = parseInt(document.getElementById('rgPackCardsPerPack').value || '5', 10);
  p.accentColor = document.getElementById('rgPackAccent').value.trim() || '#00D8FF';
  p.description = document.getElementById('rgPackDesc').value;
  rgUpdatePackPreview();
  rgRenderPackList();
}

function rgOnCoverSelect() {
  const p = rgPacks[rgActivePackIdx];
  if (!p) return;
  p.coverArt = document.getElementById('rgPackCoverSelect').value;
  rgRefreshCardCoverOptions();
  rgUpdatePackPreview();
  rgRenderPackIncludedList();
  rgRenderPackList();
}

async function rgUploadPackCover() {
  const p = rgPacks[rgActivePackIdx];
  const fileInput = document.getElementById('rgPackCoverFile');
  if (!p || !fileInput.files || !fileInput.files[0]) return;
  const file = fileInput.files[0];
  const res = await fetch('/api/pack-cover/' + encodeURIComponent(p.id || 'pack_custom') + '/upload', {
    method: 'POST',
    headers: { 'Content-Type': file.type || 'image/png' },
    body: file,
  });
  const data = await res.json();
  if (!res.ok) {
    rgShowMsg('rgPackMsgBox', data.error || '上传失败', false);
    return;
  }
  p.coverArt = data.coverArt;
  if (!rgPackCovers.includes(p.coverArt)) rgPackCovers.push(p.coverArt);
  rgRefreshCoverOptions();
  document.getElementById('rgPackCoverSelect').value = p.coverArt;
  rgUpdatePackPreview();
  rgRenderPackList();
  rgShowMsg('rgPackMsgBox', '封面上传成功，记得点击顶部「保存全部补充包」写入 packs.json。', true);
}

function rgUpdatePackPreview() {
  const p = rgPacks[rgActivePackIdx];
  if (!p) return;
  const img = document.getElementById('rgPackPreviewImg');
  img.src = rgCoverUrl(p.coverArt) + '?t=' + Date.now();
  document.getElementById('rgPackPreviewBox').style.borderColor = p.accentColor || '#00D8FF';
  document.getElementById('rgPackPreviewTitle').textContent = p.name || p.id;

  const counts = { Common: 0, Rare: 0, Epic: 0, Legendary: 0 };
  for (const cid of p.cardIds) {
    const c = cards.find(x => x.id === cid);
    if (c && counts[c.rarity] !== undefined) counts[c.rarity]++;
  }
  const warn = counts.Rare === 0 ? '<div style="color:var(--red);font-weight:900;margin-top:4px;">⚠ 至少需要 1 张稀有(Rare)牌支持保底</div>' : '';
  document.getElementById('rgPackRarityStats').innerHTML =
    `普通 ${counts.Common} · <span style="color:#38bdf8">稀有 ${counts.Rare}</span> · <span style="color:#c084fc">史诗 ${counts.Epic}</span> · <span style="color:#facc15">传说 ${counts.Legendary}</span>${warn}`;
}

// 卡池排序：默认按费用升序（同费用按编号），可切换按编号或降序；卡池网格与已收录列表共用。
function rgSortPackCards(list) {
  const sel = document.getElementById('rgPackPoolSort');
  const mode = (sel && sel.value) || 'cost';
  const byId = (a, b) => a.id.localeCompare(b.id);
  const byCost = (a, b) => a.cost - b.cost || byId(a, b);
  const cmp = mode === 'id' ? byId
    : mode === 'idDesc' ? (a, b) => -byId(a, b)
      : mode === 'costDesc' ? (a, b) => -byCost(a, b)
        : byCost;
  return list.slice().sort(cmp);
}

function rgRenderPackCardPicker() {
  const grid = document.getElementById('rgPackCardPicker');
  const p = rgPacks[rgActivePackIdx];
  if (!grid || !p) return;
  const q = (document.getElementById('rgPackPoolSearch').value || '').trim().toLowerCase();
  const rf = document.getElementById('rgPackPoolRarity').value;
  const inSet = new Set(p.cardIds);

  const pool = rgSortPackCards(cards.filter(c => {
    if (!c.collectible || c.rarity === 'Mythic') return false;
    if (rf && c.rarity !== rf) return false;
    if (q && !(c.name.toLowerCase().includes(q) || c.id.toLowerCase().includes(q) || (c.tribes || []).join(',').toLowerCase().includes(q))) return false;
    return true;
  }));

  grid.innerHTML = '';
  for (const c of pool) {
    const picked = inSet.has(c.id);
    const div = document.createElement('div');
    div.className = 'pool-card' + (picked ? ' in-deck' : '');
    div.style.borderColor = picked ? '#ffd600' : '#2e3b59';
    div.innerHTML = `
      <span class="pool-cost">${c.cost}</span>
      ${picked ? `<span class="pool-badge">✓ 已选</span>` : ''}
      <img src="/api/art/${encodeURIComponent(c.id)}" onerror="this.style.opacity=0.2" />
      <div style="font-weight:800;font-size:12px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;">${c.name}</div>
      <div style="font-size:11px;color:${RG_RARITY_COL[c.rarity] || '#94a3b8'};">${RG_RARITY_ZH[c.rarity] || c.rarity} · ${c.id}</div>`;
    div.onclick = () => {
      if (inSet.has(c.id)) p.cardIds = p.cardIds.filter(x => x !== c.id);
      else p.cardIds.push(c.id);
      rgUpdatePackPreview();
      rgRenderPackCardPicker();
      rgRenderPackIncludedList();
      rgRenderPackList();
    };
    grid.appendChild(div);
  }
}

function rgRenderPackIncludedList() {
  const p = rgPacks[rgActivePackIdx];
  const box = document.getElementById('rgPackIncludedList');
  if (!p || !box) return;
  rgRefreshCardCoverOptions();
  document.getElementById('rgPackIncludedTitle').textContent = `已收录卡牌 (${p.cardIds.length})`;
  box.innerHTML = '';
  const list = rgSortPackCards(p.cardIds.map(id => cards.find(c => c.id === id)).filter(Boolean));
  for (const c of list) {
    const isCover = !!(c.art && p.coverArt === c.art);
    const row = document.createElement('div');
    row.style.cssText = 'display:flex;justify-content:space-between;align-items:center;gap:6px;padding:4px 8px;background:var(--panel2);border-radius:7px;' + (isCover ? 'border:1px solid var(--yellow);' : '');

    const titleSpan = document.createElement('span');
    titleSpan.style.cssText = 'flex:1;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;';
    titleSpan.innerHTML = `[${c.cost}] <strong style="color:${RG_RARITY_COL[c.rarity]}">${c.name}</strong>`;
    row.appendChild(titleSpan);

    const actions = document.createElement('span');
    actions.style.cssText = 'display:flex;align-items:center;gap:6px;flex-shrink:0;';

    if (c.art) {
      const coverBtn = document.createElement('button');
      coverBtn.className = isCover ? 'btn-yellow' : 'btn-ghost';
      coverBtn.style.cssText = 'padding:2px 6px;font-size:11px;border-radius:5px;cursor:pointer;';
      coverBtn.textContent = isCover ? '★ 当前封面' : '设为封面';
      coverBtn.onclick = (e) => {
        e.stopPropagation();
        rgSetPackCoverFromCard(c);
      };
      actions.appendChild(coverBtn);
    }

    const delBtn = document.createElement('button');
    delBtn.className = 'btn-ghost';
    delBtn.style.cssText = 'padding:2px 6px;font-size:11px;color:var(--muted);cursor:pointer;';
    delBtn.textContent = '移除';
    delBtn.onclick = (e) => {
      e.stopPropagation();
      p.cardIds = p.cardIds.filter(x => x !== c.id);
      rgUpdatePackPreview();
      rgRenderPackCardPicker();
      rgRenderPackIncludedList();
      rgRenderPackList();
    };
    actions.appendChild(delBtn);

    row.appendChild(actions);
    box.appendChild(row);
  }
}

function rgCreatePack() {
  const n = rgPacks.length + 1;
  rgPacks.push({
    id: `PACK-SHOP-NEW${n}`,
    name: `新补充包 ${n}`,
    kind: 'Shop',
    description: '自定义肉鸽补充包',
    coverArt: rgPackCovers[0] || 'res://assets/packs/pack_sample_1.png',
    accentColor: '#00D8FF',
    price: 120,
    cardsPerPack: 5,
    cardIds: ['S1-005', 'S1-024', 'S1-025', 'S1-039', 'S1-066'],
  });
  rgActivePackIdx = rgPacks.length - 1;
  rgRenderPackList();
  rgLoadPackForm();
  rgRefreshEnemyDropdowns();
}

function rgDeletePack() {
  if (rgPacks.length <= 1) return;
  if (!confirm(`确认删除补充包「${rgPacks[rgActivePackIdx]?.name}」？`)) return;
  rgPacks.splice(rgActivePackIdx, 1);
  rgActivePackIdx = Math.max(0, rgActivePackIdx - 1);
  rgRenderPackList();
  rgLoadPackForm();
  rgRefreshEnemyDropdowns();
}

async function rgSimulatePack() {
  const p = rgPacks[rgActivePackIdx];
  if (!p) return;
  const res = await fetch('/api/rogue/packs/simulate', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(p),
  });
  const data = await res.json();
  const wrap = document.getElementById('rgSimResultBox');
  const list = document.getElementById('rgSimResultList');
  wrap.style.display = 'block';
  list.innerHTML = (data.pulls || []).map((x, i) =>
    `<div style="padding:4px 8px;background:var(--ink);border-radius:6px;border-left:3px solid ${RG_RARITY_COL[x.rarity]}">${i + 1}. [${x.cost}] <strong>${x.name}</strong> · <span style="color:${RG_RARITY_COL[x.rarity]}">${RG_RARITY_ZH[x.rarity]}</span>${x.wasGuaranteedRare ? ' <span style="color:var(--yellow)">★保底</span>' : ''}</div>`
  ).join('');
}

async function rgSavePacks() {
  const res = await fetch('/api/rogue/packs', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(rgPacks),
  });
  const data = await res.json();
  if (res.ok) {
    rgShowMsg('rgPackMsgBox', `✅ 已保存全部 ${data.count} 个补充包至 godot/data/rogue/packs.json！`, true);
    rgRefreshEnemyDropdowns();
    if (typeof loadCardPackRefs === 'function') loadCardPackRefs();
  } else {
    rgShowMsg('rgPackMsgBox', '❌ 保存失败：\n' + (data.errors || []).join('\n'), false);
  }
}

// ==================== 8 关 24 敌人关卡编辑 ====================

function rgRenderEnemyList() {
  const list = document.getElementById('rgEnemyList');
  if (!list) return;
  const fl = document.getElementById('rgStageFloorFilter').value;
  const q = (document.getElementById('rgEnemySearch').value || '').trim().toLowerCase();
  list.innerHTML = '';

  rgEnemies.forEach((e, idx) => {
    if (fl && String(e.floor) !== fl) return;
    if (q && !(e.name.toLowerCase().includes(q) || (e.title || '').toLowerCase().includes(q) || e.id.toLowerCase().includes(q))) return;

    const artId = (e.avatarArt || '').split('/').pop().replace('.webp', '');
    const div = document.createElement('div');
    div.className = 'card-item' + (idx === rgActiveEnemyIdx ? ' active' : '');
    div.innerHTML = `
      <img class="card-thumb" src="/api/art/${encodeURIComponent(artId)}" onerror="this.style.opacity=0.2" />
      <div class="card-meta">
        <div class="card-meta-top"><span class="cost-dot" style="background:#d97706;">F${e.floor}</span> ${e.name}</div>
        <div class="card-meta-sub">HP ${e.heroHealth} · 牌组 ${e.deck.length}+${(e.extraDeck || []).length} · 失误 ${e.aiProfile?.mistakePercent ?? 0}%</div>
      </div>`;
    div.onclick = () => {
      rgActiveEnemyIdx = idx;
      rgRenderEnemyList();
      rgLoadEnemyForm();
    };
    list.appendChild(div);
  });
}

function rgLoadEnemyForm() {
  const e = rgEnemies[rgActiveEnemyIdx];
  if (!e) return;
  document.getElementById('rgEnId').value = e.id || '';
  document.getElementById('rgEnFloor').value = e.floor ?? 1;
  document.getElementById('rgEnName').value = e.name || '';
  document.getElementById('rgEnTitle').value = e.title || '';
  document.getElementById('rgEnHp').value = e.heroHealth ?? 12;
  document.getElementById('rgEnHeroId').value = e.heroId || 'H-KAIBA';
  document.getElementById('rgEnPackId').value = e.enemyPackId || '';
  document.getElementById('rgEnAvatar').value = e.avatarArt || '';

  const ai = e.aiProfile || { name: '标准', boardWeightPct: 100, aggroWeightPct: 100, handWeightPct: 100, mistakePercent: 0, smartDiscover: true };
  e.aiProfile = ai;
  document.getElementById('rgAiName').value = ai.name || '';
  document.getElementById('rgAiMistake').value = ai.mistakePercent ?? 0;
  document.getElementById('rgAiBoard').value = ai.boardWeightPct ?? 100;
  document.getElementById('rgAiAggro').value = ai.aggroWeightPct ?? 100;
  document.getElementById('rgAiHand').value = ai.handWeightPct ?? 100;
  document.getElementById('rgAiSmart').checked = ai.smartDiscover !== false;

  document.getElementById('rgEnHeroPowerJson').value = JSON.stringify(e.heroPower || null, null, 2);
  document.getElementById('rgEnSpecialRulesJson').value = JSON.stringify(e.specialRules || [], null, 2);

  rgRenderEnemyRelics();
  rgRenderEnemyCardAdder();
  rgRenderEnemyDeckList();
}

function rgSyncEnemyForm() {
  const e = rgEnemies[rgActiveEnemyIdx];
  if (!e) return;
  e.id = document.getElementById('rgEnId').value.trim();
  e.floor = parseInt(document.getElementById('rgEnFloor').value || '1', 10);
  e.name = document.getElementById('rgEnName').value.trim();
  e.title = document.getElementById('rgEnTitle').value.trim();
  e.heroHealth = parseInt(document.getElementById('rgEnHp').value || '12', 10);
  e.heroId = document.getElementById('rgEnHeroId').value;
  e.enemyPackId = document.getElementById('rgEnPackId').value;
  e.avatarArt = document.getElementById('rgEnAvatar').value.trim();
  e.aiProfile = {
    name: document.getElementById('rgAiName').value.trim() || '标准',
    mistakePercent: parseInt(document.getElementById('rgAiMistake').value || '0', 10),
    boardWeightPct: parseInt(document.getElementById('rgAiBoard').value || '100', 10),
    aggroWeightPct: parseInt(document.getElementById('rgAiAggro').value || '100', 10),
    handWeightPct: parseInt(document.getElementById('rgAiHand').value || '100', 10),
    smartDiscover: document.getElementById('rgAiSmart').checked,
  };
  rgRenderEnemyList();
}

function rgSyncEnemyJson() {
  const e = rgEnemies[rgActiveEnemyIdx];
  if (!e) return;
  try {
    e.heroPower = JSON.parse(document.getElementById('rgEnHeroPowerJson').value);
    e.specialRules = JSON.parse(document.getElementById('rgEnSpecialRulesJson').value);
    rgShowMsg('rgEnemyMsgBox', 'JSON 格式合法（点击顶部「保存全部关卡敌人」生效）', true);
  } catch (err) {
    rgShowMsg('rgEnemyMsgBox', 'JSON 解析错误：' + err.message, false);
  }
}

function rgRenderEnemyRelics() {
  const e = rgEnemies[rgActiveEnemyIdx];
  const box = document.getElementById('rgEnRelicChips');
  if (!e || !box) return;
  e.relicIds = e.relicIds || [];
  box.innerHTML = '';
  for (const r of rgRelics) {
    const on = e.relicIds.includes(r.id);
    const chip = document.createElement('span');
    chip.className = 'chip' + (on ? ' on-cyan' : '');
    chip.title = r.description;
    chip.textContent = `${r.id} ${r.name}`;
    chip.onclick = () => {
      if (e.relicIds.includes(r.id)) e.relicIds = e.relicIds.filter(x => x !== r.id);
      else e.relicIds.push(r.id);
      rgRenderEnemyRelics();
    };
    box.appendChild(chip);
  }
}

function rgRenderEnemyCardAdder() {
  const e = rgEnemies[rgActiveEnemyIdx];
  const box = document.getElementById('rgEnAddResults');
  if (!e || !box) return;
  const q = (document.getElementById('rgEnAddCardSearch').value || '').trim().toLowerCase();
  const matches = cards.filter(c => c.collectible && (!q || c.name.toLowerCase().includes(q) || c.id.toLowerCase().includes(q)))
    .sort((a, b) => a.cost - b.cost || a.id.localeCompare(b.id))
    .slice(0, 30);
  box.innerHTML = '';
  for (const c of matches) {
    const isFus = wbIsFusion(c);
    const row = document.createElement('div');
    row.style.cssText = 'display:flex;justify-content:space-between;padding:4px 8px;background:var(--ink);border-radius:6px;cursor:pointer;font-size:12px;';
    row.innerHTML = `<span>[${c.cost}] <strong>${c.name}</strong> ${isFus ? '<span style="color:var(--magenta)">[额外]</span>' : ''}</span><span style="color:var(--cyan);">＋加入</span>`;
    row.onclick = () => {
      if (isFus) { e.extraDeck = e.extraDeck || []; e.extraDeck.push(c.id); }
      else { e.deck.push(c.id); }
      rgRenderEnemyDeckList();
      rgRenderEnemyList();
    };
    box.appendChild(row);
  }
}

function rgRenderEnemyDeckList() {
  const e = rgEnemies[rgActiveEnemyIdx];
  const box = document.getElementById('rgEnDeckList');
  if (!e || !box) return;
  e.extraDeck = e.extraDeck || [];
  document.getElementById('rgEnDeckTitle').textContent = `敌方牌组 (主 ${e.deck.length} / 额 ${e.extraDeck.length})`;
  box.innerHTML = '';

  const renderZone = (ids, isExtra) => {
    const grouped = {};
    for (const id of ids) grouped[id] = (grouped[id] || 0) + 1;
    const entries = Object.keys(grouped).map(id => ({ card: cards.find(c => c.id === id), id, cnt: grouped[id] }))
      .sort((a, b) => (a.card?.cost ?? 0) - (b.card?.cost ?? 0) || a.id.localeCompare(b.id));
    for (const item of entries) {
      const row = document.createElement('div');
      row.style.cssText = 'display:flex;justify-content:space-between;padding:4px 8px;background:var(--panel2);border-radius:6px;cursor:pointer;font-size:12px;';
      row.innerHTML = `<span>${isExtra ? '<span style="color:var(--magenta)">[额外]</span> ' : ''}[${item.card?.cost ?? '?'}] <strong>${item.card?.name || item.id}</strong></span><span>×${item.cnt} <span style="color:var(--red)">−</span></span>`;
      row.onclick = () => {
        const arr = isExtra ? e.extraDeck : e.deck;
        const idx = arr.lastIndexOf(item.id);
        if (idx >= 0) arr.splice(idx, 1);
        rgRenderEnemyDeckList();
        rgRenderEnemyList();
      };
      box.appendChild(row);
    }
  };
  renderZone(e.deck, false);
  renderZone(e.extraDeck, true);
}

function rgCreateEnemy() {
  const floor = parseInt(document.getElementById('rgStageFloorFilter').value || '1', 10);
  const idx = rgEnemies.filter(x => x.floor === floor).length + 1;
  rgEnemies.push({
    id: `E-${String(floor).padStart(2, '0')}-NEW${idx}`,
    name: `新敌人 ${floor}-${idx}`,
    floor,
    title: '自定义关卡对手',
    heroId: 'H-KAIBA',
    avatarArt: 'res://assets/cards/S1-025.webp',
    heroHealth: floor <= 3 ? 12 : floor <= 6 ? 22 : 32,
    heroPower: { name: '蓄力打击', cost: 2, text: '对一名敌方角色造成1点法术伤害。', effects: [{ trigger: 'HeroPower', target: { who: 'Chosen', side: 'Enemy', kind: 'Character' }, actions: [{ op: 'Damage', amount: 1, spell: true, target: { who: 'Chosen' } }] }] },
    deck: ['S1-025', 'S1-025', 'S1-032', 'S1-032', 'S1-024', 'S1-024', 'S1-033', 'S1-033', 'S1-066', 'S1-066'],
    extraDeck: [],
    aiProfile: { name: '标准', boardWeightPct: 100, aggroWeightPct: 100, handWeightPct: 100, mistakePercent: 10, smartDiscover: true },
    specialRules: [],
    relicIds: [],
    enemyPackId: 'PACK-ENEMY-WARRIOR',
  });
  rgActiveEnemyIdx = rgEnemies.length - 1;
  rgRenderEnemyList();
  rgLoadEnemyForm();
}

function rgDuplicateEnemy() {
  const cur = rgEnemies[rgActiveEnemyIdx];
  if (!cur) return;
  const copy = JSON.parse(JSON.stringify(cur));
  copy.id = cur.id + '-COPY';
  copy.name = cur.name + ' (复制)';
  rgEnemies.push(copy);
  rgActiveEnemyIdx = rgEnemies.length - 1;
  rgRenderEnemyList();
  rgLoadEnemyForm();
}

function rgDeleteEnemy() {
  if (rgEnemies.length <= 1) return;
  if (!confirm(`确认删除敌人「${rgEnemies[rgActiveEnemyIdx]?.name}」？`)) return;
  rgEnemies.splice(rgActiveEnemyIdx, 1);
  rgActiveEnemyIdx = Math.max(0, rgActiveEnemyIdx - 1);
  rgRenderEnemyList();
  rgLoadEnemyForm();
}

async function rgSaveEnemies() {
  const res = await fetch('/api/rogue/enemies', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(rgEnemies),
  });
  const data = await res.json();
  if (res.ok) {
    rgShowMsg('rgEnemyMsgBox', `✅ 已保存全部 ${data.count} 名关卡敌人至 godot/data/rogue/enemies.json！`, true);
  } else {
    rgShowMsg('rgEnemyMsgBox', '❌ 保存失败：\n' + (data.errors || []).join('\n'), false);
  }
}
