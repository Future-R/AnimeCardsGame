// 肉鸽补充包编辑器 & 8 关 24 敌人关卡编辑器前端逻辑
let rgLoaded = false;
let rgRelics = [];
let rgPacks = [];
let rgEnemies = [];
let rgHeroConfigs = [];
let rgPackCovers = [];
let rgArtOptions = [];
let rgRelicEffectKinds = [];
let rgActivePackIdx = 0;
let rgActiveEnemyIdx = 0;
let rgActiveHeroIdx = 0;
let rgActiveRelicIdx = 0;
let rgHeroJsonOk = true;
let rgEconomy = null;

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
  } else if (tab === 'heroes') {
    rgRenderHeroList();
    rgLoadHeroForm();
  } else if (tab === 'relics') {
    rgRenderRelicList();
    rgLoadRelicForm();
  } else if (tab === 'dp') {
    rgRenderDpForm();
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
  rgHeroConfigs = data.heroes || [];
  rgPackCovers = data.packCovers || [];
  rgArtOptions = data.artOptions || [];
  rgEconomy = data.economy || {};
  rgRelicEffectKinds = data.relicEffectKinds || [];
  rgLoaded = true;
  rgEnsureHeroConfigs();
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
    if (q && !(c.name.toLowerCase().includes(q) || c.id.toLowerCase().includes(q) || cardTribeSearchText(c).includes(q))) return false;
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
  rgFillArtSelect('rgEnAvatar', e.avatarArt || '');
  rgUpdateArtPreview('rgEnAvatarPreview', e.avatarArt || '');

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
  rgFillArtSelect('rgEnSkillIcon', e.heroPower?.icon || '');
  rgUpdateArtPreview('rgEnSkillIconPreview', e.heroPower?.icon || '');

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
  rgUpdateArtPreview('rgEnAvatarPreview', e.avatarArt);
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

function rgSetEnemySkillIcon() {
  const e = rgEnemies[rgActiveEnemyIdx];
  if (!e) return;
  const icon = document.getElementById('rgEnSkillIcon').value;
  try {
    const hp = JSON.parse(document.getElementById('rgEnHeroPowerJson').value || 'null');
    if (hp) { hp.icon = icon; document.getElementById('rgEnHeroPowerJson').value = JSON.stringify(hp, null, 2); }
    e.heroPower = hp;
  } catch { /* JSON 非法时仅保留选择，等待用户修正 */ }
  rgUpdateArtPreview('rgEnSkillIconPreview', icon);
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

// ==================== 英雄 / 神器编辑器 ====================

function rgArtUrl(resPath) {
  if (!resPath) return '';
  if (resPath.startsWith('res://assets/cards/')) {
    const matched = cards.find(c => c.art === resPath);
    if (matched) return '/api/art/' + encodeURIComponent(matched.id);
    const stem = resPath.split('/').pop().replace(/\.[^.]+$/, '');
    return '/api/art/' + encodeURIComponent(stem);
  }
  if (resPath.startsWith('res://assets/')) {
    const parts = resPath.slice('res://assets/'.length).split('/');
    if (parts.length === 2 && ['heroes', 'relics', 'enemies', 'packs'].includes(parts[0]))
      return `/api/rogue/art/${parts[0]}/${encodeURIComponent(parts[1])}`;
  }
  return rgCoverUrl(resPath);
}

function rgFillArtSelect(selectId, current) {
  const sel = document.getElementById(selectId);
  if (!sel) return;
  const opts = rgArtOptions.slice();
  if (current && !opts.some(o => o.path === current)) opts.unshift({ path: current, label: '当前：' + current.split('/').pop() });
  sel.innerHTML = '<option value="">（无）</option>' +
    opts.map(o => `<option value="${o.path}"${o.path === current ? ' selected' : ''}>${o.label}</option>`).join('');
}

function rgUpdateArtPreview(imgId, path) {
  const img = document.getElementById(imgId);
  if (!img) return;
  img.src = path ? rgArtUrl(path) : '';
  img.style.opacity = path ? '1' : '0.15';
}

function rgEnsureHeroConfigs() {
  rgHeroConfigs = rgHeroConfigs || [];
  for (const h of wbHeroes) {
    if (h.selectable === false) continue; // 衍生物英雄（如凯露）不作为出战英雄，无需冒险技能
    if (!rgHeroConfigs.some(c => c.heroId === h.id)) {
      const starter = rgPacks.find(p => p.kind === 'Character') || rgPacks[0];
      rgHeroConfigs.push({
        heroId: h.id,
        adventureSkillName: '未命名冒险技能',
        adventureSkillDesc: '',
        skillKind: 'WealthyMerchant',
        starterPackId: starter ? starter.id : '',
        startingDpBonus: 0, shopDiscountPct: 0, freeShopRefreshes: 0,
        rewardDiscoverBonus: 0, extraEnemyPacksOnWin: 0, extraStartingPacks: 0,
        unlockedByDefault: true,
      });
    }
  }
}

function rgRenderHeroList() {
  const box = document.getElementById('rgHeroList');
  if (!box) return;
  const q = (document.getElementById('rgHeroSearch')?.value || '').trim().toLowerCase();
  box.innerHTML = '';
  wbHeroes.forEach((h, idx) => {
    const cfg = rgHeroConfigs.find(c => c.heroId === h.id) || {};
    if (q && !(h.name.toLowerCase().includes(q) || h.id.toLowerCase().includes(q))) return;
    const item = document.createElement('div');
    item.className = 'card-item' + (idx === rgActiveHeroIdx ? ' active' : '');
    item.onclick = () => { rgActiveHeroIdx = idx; rgLoadHeroForm(); rgRenderHeroList(); };
    item.innerHTML = `
      <img class="card-thumb" src="${rgArtUrl(h.art)}" onerror="this.style.opacity=0.2" />
      <div class="card-meta">
        <div class="card-meta-top"><span>${h.name}</span></div>
        <div class="card-meta-sub">${h.id} · ${cfg.adventureSkillName || '无冒险技能'}${h.selectable === false ? ' · 衍生物英雄' : ''}</div>
      </div>`;
    box.appendChild(item);
  });
}

function rgLoadHeroForm() {
  const h = wbHeroes[rgActiveHeroIdx];
  if (!h) return;
  rgEnsureHeroConfigs();
  const cfg = rgHeroConfigs.find(c => c.heroId === h.id);
  h.heroPower = h.heroPower || { name: '新技能', cost: 2, text: '', effects: [] };
  document.getElementById('rgHeroId').value = h.id;
  document.getElementById('rgHeroName').value = h.name || '';
  document.getElementById('rgHeroHealth').value = h.health ?? 30;
  document.getElementById('rgHeroSelectable').checked = h.selectable !== false;
  rgFillArtSelect('rgHeroArtSelect', h.art || '');
  rgUpdateArtPreview('rgHeroArtPreview', h.art || '');
  document.getElementById('rgHeroPowerName').value = h.heroPower.name || '';
  document.getElementById('rgHeroPowerCost').value = h.heroPower.cost ?? 2;
  document.getElementById('rgHeroPowerPassive').checked = !!h.heroPower.passive;
  document.getElementById('rgHeroPowerText').value = h.heroPower.text || '';
  rgFillArtSelect('rgHeroPowerIconSelect', h.heroPower.icon || '');
  rgUpdateArtPreview('rgHeroPowerIconPreview', h.heroPower.icon || '');
  document.getElementById('rgHeroPowerEffects').value = JSON.stringify(h.heroPower.effects || [], null, 2);

  document.getElementById('rgAdvName').value = cfg.adventureSkillName || '';
  document.getElementById('rgAdvDesc').value = cfg.adventureSkillDesc || '';
  document.getElementById('rgAdvDp').value = cfg.startingDpBonus ?? 0;
  document.getElementById('rgAdvPacks').value = cfg.extraStartingPacks ?? 0;
  document.getElementById('rgAdvDiscount').value = cfg.shopDiscountPct ?? 0;
  document.getElementById('rgAdvRefresh').value = cfg.freeShopRefreshes ?? 0;
  document.getElementById('rgAdvDiscover').value = cfg.rewardDiscoverBonus ?? 0;
  document.getElementById('rgAdvEnemyPacks').value = cfg.extraEnemyPacksOnWin ?? 0;
  document.getElementById('rgAdvUnlocked').checked = cfg.unlockedByDefault !== false;
  const pSel = document.getElementById('rgAdvStarterPack');
  pSel.innerHTML = rgPacks.map(p => `<option value="${p.id}">[${RG_KIND_ZH[p.kind] || p.kind}] ${p.name} (${p.id})</option>`).join('');
  pSel.value = cfg.starterPackId || '';
}

function rgSyncHeroForm() {
  const h = wbHeroes[rgActiveHeroIdx];
  if (!h) return;
  const cfg = rgHeroConfigs.find(c => c.heroId === h.id);
  h.name = document.getElementById('rgHeroName').value.trim();
  h.health = parseInt(document.getElementById('rgHeroHealth').value || '30', 10);
  h.selectable = document.getElementById('rgHeroSelectable').checked;
  h.art = document.getElementById('rgHeroArtSelect').value;
  h.heroPower = h.heroPower || {};
  h.heroPower.name = document.getElementById('rgHeroPowerName').value.trim();
  h.heroPower.cost = parseInt(document.getElementById('rgHeroPowerCost').value || '2', 10);
  h.heroPower.passive = document.getElementById('rgHeroPowerPassive').checked;
  h.heroPower.text = document.getElementById('rgHeroPowerText').value.trim();
  h.heroPower.icon = document.getElementById('rgHeroPowerIconSelect').value;
  try {
    h.heroPower.effects = JSON.parse(document.getElementById('rgHeroPowerEffects').value || '[]');
    rgHeroJsonOk = true;
  } catch (err) {
    rgHeroJsonOk = false;
    rgShowMsg('rgHeroMsgBox', '技能效果 JSON 语法错误：' + err.message, false);
  }
  if (cfg) {
    cfg.adventureSkillName = document.getElementById('rgAdvName').value.trim();
    cfg.adventureSkillDesc = document.getElementById('rgAdvDesc').value.trim();
    cfg.startingDpBonus = parseInt(document.getElementById('rgAdvDp').value || '0', 10);
    cfg.extraStartingPacks = parseInt(document.getElementById('rgAdvPacks').value || '0', 10);
    cfg.shopDiscountPct = parseInt(document.getElementById('rgAdvDiscount').value || '0', 10);
    cfg.freeShopRefreshes = parseInt(document.getElementById('rgAdvRefresh').value || '0', 10);
    cfg.rewardDiscoverBonus = parseInt(document.getElementById('rgAdvDiscover').value || '0', 10);
    cfg.extraEnemyPacksOnWin = parseInt(document.getElementById('rgAdvEnemyPacks').value || '0', 10);
    cfg.unlockedByDefault = document.getElementById('rgAdvUnlocked').checked;
    cfg.starterPackId = document.getElementById('rgAdvStarterPack').value;
  }
  rgUpdateArtPreview('rgHeroArtPreview', h.art);
  rgUpdateArtPreview('rgHeroPowerIconPreview', h.heroPower.icon);
}

async function rgSaveHeroes() {
  rgSyncHeroForm();
  if (!rgHeroJsonOk) { rgShowMsg('rgHeroMsgBox', '技能效果 JSON 不合法，未保存', false); return; }
  const r1 = await fetch('/api/heroes', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(wbHeroes) });
  const d1 = await r1.json();
  if (!r1.ok) { rgShowMsg('rgHeroMsgBox', '基础英雄保存失败：' + (d1.errors || [d1.error]).join('；'), false); return; }
  const r2 = await fetch('/api/rogue/heroes', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(rgHeroConfigs) });
  const d2 = await r2.json();
  if (!r2.ok) { rgShowMsg('rgHeroMsgBox', '冒险技能保存失败：' + (d2.errors || [d2.error]).join('；'), false); return; }
  await reloadCards();
  rgShowMsg('rgHeroMsgBox', '✅ 英雄基础数据与冒险技能已保存', true);
}

// ---------- 神器 ----------

function rgRenderRelicList() {
  const box = document.getElementById('rgRelicList');
  if (!box) return;
  const q = (document.getElementById('rgRelicSearch')?.value || '').trim().toLowerCase();
  box.innerHTML = '';
  rgRelics.forEach((r, idx) => {
    if (q && !(r.name.toLowerCase().includes(q) || r.id.toLowerCase().includes(q))) return;
    const item = document.createElement('div');
    item.className = 'card-item' + (idx === rgActiveRelicIdx ? ' active' : '');
    item.onclick = () => { rgActiveRelicIdx = idx; rgLoadRelicForm(); rgRenderRelicList(); };
    item.innerHTML = `
      <img class="card-thumb" src="${rgArtUrl(r.icon)}" onerror="this.style.opacity=0.15" />
      <div class="card-meta">
        <div class="card-meta-top"><span>${r.name}</span></div>
        <div class="card-meta-sub">${r.id} · ${r.shopPrice ?? 0} DP</div>
      </div>`;
    box.appendChild(item);
  });
}

function rgLoadRelicForm() {
  const r = rgRelics[rgActiveRelicIdx];
  if (!r) return;
  document.getElementById('rgRelicId').value = r.id || '';
  document.getElementById('rgRelicName').value = r.name || '';
  document.getElementById('rgRelicDesc').value = r.description || '';
  document.getElementById('rgRelicPrice').value = r.shopPrice ?? 0;
  const eSel = document.getElementById('rgRelicEffect');
  eSel.innerHTML = rgRelicEffectKinds.map(k => `<option value="${k}"${k === r.effectKind ? ' selected' : ''}>${k}</option>`).join('');
  rgFillArtSelect('rgRelicIconSelect', r.icon || '');
  rgUpdateArtPreview('rgRelicIconPreview', r.icon || '');
  rgUpdateRelicPreview();
}

function rgSyncRelicForm() {
  const r = rgRelics[rgActiveRelicIdx];
  if (!r) return;
  r.id = document.getElementById('rgRelicId').value.trim();
  r.name = document.getElementById('rgRelicName').value.trim();
  r.description = document.getElementById('rgRelicDesc').value.trim();
  r.shopPrice = parseInt(document.getElementById('rgRelicPrice').value || '0', 10);
  r.effectKind = document.getElementById('rgRelicEffect').value;
  r.icon = document.getElementById('rgRelicIconSelect').value;
  rgUpdateArtPreview('rgRelicIconPreview', r.icon);
  rgUpdateRelicPreview();
}

function rgUpdateRelicPreview() {
  const r = rgRelics[rgActiveRelicIdx];
  if (!r) return;
  document.getElementById('rgRelicBigIcon').src = rgArtUrl(r.icon);
  document.getElementById('rgRelicBigName').textContent = r.name || '';
  document.getElementById('rgRelicBigDesc').textContent = r.description || '';
  document.getElementById('rgRelicBigPrice').textContent = `◆ ${r.shopPrice ?? 0} DP`;
}

function rgCreateRelic() {
  let max = 0;
  rgRelics.forEach(r => {
    const m = /^R-(\d+)$/.exec(r.id || '');
    if (m) max = Math.max(max, parseInt(m[1], 10));
  });
  const id = 'R-' + String(max + 1).padStart(2, '0');
  rgRelics.push({ id, name: '新神器', description: '', icon: '', effectKind: rgRelicEffectKinds[0] || 'DoubleBattlecry', shopPrice: 220 });
  rgActiveRelicIdx = rgRelics.length - 1;
  rgRenderRelicList();
  rgLoadRelicForm();
}

async function rgSaveRelics() {
  rgSyncRelicForm();
  const resp = await fetch('/api/rogue/relics', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(rgRelics) });
  const data = await resp.json();
  if (!resp.ok) { rgShowMsg('rgRelicMsgBox', '保存失败：' + (data.errors || [data.error]).join('；'), false); return; }
  rgShowMsg('rgRelicMsgBox', '✅ 神器数据已保存', true);
}

// ---------- 通用图片上传 ----------

async function rgUploadArt(kind, target, input) {
  const file = input.files && input.files[0];
  input.value = '';
  if (!file) return;
  const hero = wbHeroes[rgActiveHeroIdx];
  const relic = rgRelics[rgActiveRelicIdx];
  const enemy = rgEnemies[rgActiveEnemyIdx];
  const id = target === 'hero' || target === 'heropower' ? hero?.id : target === 'relic' ? relic?.id : enemy?.id;
  if (!id) return;
  const uploadId = target === 'heropower' ? id + '_power' : target === 'enemyskill' ? id + '_skill' : id;

  const bmp = await createImageBitmap(file);
  const side = Math.min(bmp.width, bmp.height);
  const outSide = Math.min(512, side);
  const canvas = document.createElement('canvas');
  canvas.width = outSide; canvas.height = outSide;
  const ctx = canvas.getContext('2d');
  const sx = Math.floor((bmp.width - side) / 2);
  const sy = Math.floor((bmp.height - side) / 2);
  ctx.drawImage(bmp, sx, sy, side, side, 0, 0, outSide, outSide);
  const blob = await new Promise(res => canvas.toBlob(res, 'image/webp', 0.92));
  if (!blob) return;

  const resp = await fetch(`/api/rogue/art/${kind}/${encodeURIComponent(uploadId)}/upload`, {
    method: 'POST', headers: { 'Content-Type': 'image/webp' }, body: blob,
  });
  const data = await resp.json();
  if (!resp.ok) { alert('上传失败：' + (data.error || resp.status)); return; }
  if (!rgArtOptions.some(o => o.path === data.art)) rgArtOptions.push({ path: data.art, label: '上传 · ' + data.fileName });

  if (target === 'hero') {
    document.getElementById('rgHeroArtSelect').value = data.art;
  } else if (target === 'heropower') {
    document.getElementById('rgHeroPowerIconSelect').value = data.art;
  } else if (target === 'relic') {
    document.getElementById('rgRelicIconSelect').value = data.art;
  } else if (target === 'enemyskill') {
    rgFillArtSelect('rgEnSkillIcon', data.art);
    rgSetEnemySkillIcon();
  } else {
    rgFillArtSelect('rgEnAvatar', data.art);
  }
  if (target === 'hero' || target === 'heropower') rgSyncHeroForm();
  else if (target === 'relic') rgSyncRelicForm();
  else rgSyncEnemyForm();
}


// ==================== DP 计分配置 ====================

const RG_DP_FIELDS = [
  { labelKey: 'winBaseLabel', title: '胜场基础奖', nums: [['winBaseDp', '基础 DP'], ['winFloorStepDp', '每关递增']] },
  { labelKey: 'noDamageLabel', title: '无伤完胜', nums: [['noDamageBonusDp', 'DP']] },
  { labelKey: 'comebackLabel', title: '逆境翻盘', nums: [['comebackBonusDp', 'DP']] },
  { labelKey: 'quickWinLabel', title: '速战速决', nums: [['quickWinTurnLimit', '回合数阈值'], ['quickWinBonusDp', 'DP']] },
  { labelKey: 'fusionLabel', title: '融合召唤', nums: [['fusionBonusPerSummonDp', '每次 DP'], ['fusionBonusMaxDp', '上限 DP']] },
  { labelKey: 'spellMasterLabel', title: '魔法大师', nums: [['spellMasterThreshold', '施法次数阈值'], ['spellMasterBonusDp', 'DP']] },
  { labelKey: 'trapLabel', title: '陷阱战术大师', nums: [['trapTriggerBonusDp', 'DP']] },
  { labelKey: 'overkillLabel', title: '绝杀溢出', nums: [['overkillBonusPerDamageDp', '每点 DP'], ['overkillBonusMaxDp', '上限 DP']] },
  { labelKey: 'remainingHpLabel', title: '剩余生命', nums: [['remainingHpDpPerPoint', '每点生命 DP']] },
  { labelKey: 'penaltyLabel', title: '进阶惩罚条目', nums: [] },
];

function rgRenderDpForm() {
  const box = document.getElementById('dpRows');
  if (!box) return;
  const eco = rgEconomy || {};
  box.innerHTML = RG_DP_FIELDS.map(f => {
    const nums = f.nums.map(([key, cap]) => `
      <div style="width:170px;">
        <label>${cap}</label>
        <input type="number" id="dp_${key}" value="${eco[key] ?? 0}" />
      </div>`).join('');
    return `<div class="section" style="margin-bottom:10px;">
      <div style="display:flex;gap:12px;align-items:flex-end;flex-wrap:wrap;">
        <div style="flex:1;min-width:320px;">
          <label>${f.title} · 条目名称</label>
          <input id="dp_${f.labelKey}" value="${(eco[f.labelKey] ?? '').replace(/"/g, '&quot;')}" />
        </div>
        ${nums}
      </div>
    </div>`;
  }).join('');
}

function rgReadNum(id) {
  const el = document.getElementById(id);
  const v = el ? parseInt(el.value, 10) : 0;
  return Number.isFinite(v) ? v : 0;
}

async function rgSaveEconomy() {
  const eco = Object.assign({}, rgEconomy || {});
  for (const f of RG_DP_FIELDS) {
    const el = document.getElementById('dp_' + f.labelKey);
    if (el) eco[f.labelKey] = el.value;
    for (const [key] of f.nums) eco[key] = rgReadNum('dp_' + key);
  }
  const resp = await fetch('/api/rogue/economy', {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(eco)
  });
  const data = await resp.json();
  if (!resp.ok) {
    rgShowMsg('rgDpMsgBox', '保存失败：' + (data.errors || [data.error]).join('；'), false);
    return;
  }
  rgEconomy = eco;
  rgShowMsg('rgDpMsgBox', '✅ DP 计分配置已保存（economy.json）', true);
}
