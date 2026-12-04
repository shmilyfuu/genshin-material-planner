import {weaponExperience,WEAPON_ORES} from './weapon-exp.mjs';
import {characterExperience,EXPERIENCE_BOOKS} from './character-exp.mjs';
import {calcTieredDeficit, safeEval} from './core.mjs';
import {weaponOrdinal} from './planner-model.mjs';
import {buildNanokaDemand} from './hybrid-calculator.mjs';

const idOf = (material) => {
  const value = Number(material?.id);
  return Number.isSafeInteger(value) && value > 0 ? String(value) : '';
};

export function migrateLegacyInventory(inventory, character, weapon, rules = {}, missing = null) {
  const values = {};
  const assign = (material, input) => {
    const id = idOf(material);
    if (!id && typeof input === 'string' && input.trim()) missing?.push(input);
    if (id && typeof input === 'string' && input.trim()) {
      if (!Object.hasOwn(values, id)) values[id] = input.slice(0, 120);
    }
  };
  assign({id: 202}, inventory?.gold);
  for (const key of ['spec','boss','weekly','crown']) {
    assign(character?.materials?.[key], inventory?.[key]);
  }
  for (const [key, materials] of [
    ['books', character?.materials?.books],
    ['charGems', character?.materials?.charGems],
    ['weapGems', weapon?.materials?.weapGems],
    ['cult', character?.materials?.cult],
    ['matA', weapon?.materials?.matA],
    ['matB', weapon?.materials?.matB]
  ]) {
    if ((key === 'matA' && rules.matAIntoCult)
      || (key === 'matB' && rules.matBIntoCult)) continue;
    const input = inventory?.[key];
    if (!Array.isArray(input)) continue;
    for (let i=0; i<input.length; i++) {
      const material = key === 'cult' && i === 3
        ? rules.matAIntoCult ? weapon?.materials?.matA?.[2] : null
        : materials?.[i];
      assign(material, input[i]);
    }
  }
  return values;
}

export function calculateMultiPlan(entries, inventory = {}) {
  const materials = new Map();
  const familyLinks = [];
  const incomplete = [];
  const unavailable = [];
  let hasAnyTarget = false;

  for (const entry of entries) {
    const plan = entry?.plan;
    if (plan?.enabled === false || plan?.completed === true) continue;
    const charId = String(plan?.source?.selectedCharacterId || '');
    const weaponId = String(plan?.source?.selectedWeaponId || '');
    if (!charId && !weaponId) continue;
    if ((charId && !entry.characterProfile)
      || (weaponId && !entry.weaponProfile)) {
      unavailable.push(plan?.source?.selectedCharacterName
        || plan?.source?.selectedWeaponName || '未载入的养成对象');
      continue;
    }
    let built;
    try { built = buildNanokaDemand({
      config: plan.config,
      characterProfile: entry.characterProfile,
      weaponProfile: entry.weaponProfile,
      parts: {character: Boolean(charId), weapon: Boolean(weaponId)}
    }); } catch(error) { unavailable.push((plan.source.selectedCharacterName||plan.source.selectedWeaponName||'培养目标')+' · '+error.message); continue; }
    for (const group of built.groups) {
      const link = [];
      for (const row of group.rows) {
        const id = String(row.id);
        const old = materials.get(id);
        if (old) {
          old.count += row.count;
          if (!old.rank && row.rank) old.rank = row.rank;
          if (!old.name && row.name) old.name = row.name;
          if (old.kind !== row.kind) old.kind = '共同材料';
        } else {
          materials.set(id, {...row, id, count: row.count});
        }
        if (group.family) link.push(id);
      }
      if (link.length) familyLinks.push({
        ids: link, title: group.title
      });
    }
    if (built.unrecognized.length) {
      for (const row of built.unrecognized) {
        incomplete.push({...row, plan: plan.source.selectedCharacterName
          || plan.source.selectedWeaponName || '培养项'});
      }
    }
  }

  const experience=characterExperience(entries,inventory),weaponExp=weaponExperience(entries,inventory);
  if(experience.total||weaponExp.total){
    const row=materials.get('202')||{id:'202',name:'摩拉',rank:3,kind:'基础材料',count:0};
    row.count+=experience.mora+weaponExp.mora;materials.set('202',row);
  }
  const parent = new Map([...materials.keys()].map(id => [id, id]));
  const find = (id) => {
    let root = id;
    while (parent.get(root) !== root) root = parent.get(root);
    while (id !== root) {
      const next = parent.get(id);
      parent.set(id, root);
      id = next;
    }
    return root;
  };
  for (const {ids} of familyLinks) {
    for (const id of ids.slice(1)) parent.set(find(id),find(ids[0]));
  }

  const grouped = new Map();
  for (const row of materials.values()) {
    const root = find(row.id);
    const group = grouped.get(root) || {rows:[], titles:new Set(),family:false};
    group.rows.push(row);
    grouped.set(root,group);
  }
  for (const link of familyLinks) {
    const root = find(link.ids[0]);
    const group = grouped.get(root);
    group.family = true;
    group.titles.add(link.title);
  }

  const groups = [...grouped.values()].map(group => {
    const rows = group.rows.sort((a,b) => a.rank-b.rank || Number(a.id)-Number(b.id))
      .map(item => {
        const raw = inventory?.[item.id] ?? '';
        const stock = safeEval(raw);
        return {...item, stock, lack: 0};
      });
    let totalBase = 0;
    if (group.family) {
      const calc = calcTieredDeficit(
        rows.map(row => row.count),
        rows.map(row => row.stock)
      );
      totalBase = calc.totalBase;
      rows.forEach((row,i) => {row.lack=calc.optimal[i];});
    } else {
      rows.forEach(row => {row.lack=Math.max(0,row.count-row.stock);});
    }
    hasAnyTarget ||= rows.some(row => row.count > 0);
    return {
      title: group.titles.size > 1 ? '共同培养材料'
        : [...group.titles][0] || rows[0].kind,
      family: group.family,
      rows,
      totalBase,
      hasDeficit: rows.some(row => row.lack > 0)
    };
  });
  groups.sort((a,b) => a.title.localeCompare(b.title, 'zh-CN'));
  return {
    groups,
    hasAnyTarget,
    hasAnyDeficit: groups.some(group => group.hasDeficit),
    incomplete, unavailable, experience, weaponExperience:weaponExp,
    materials: [...materials.values()]
  };
}


export function collectInventoryCatalog(entries) {
  const seen = new Set();
  const sections = {
    basicInventory: [], cultInventory: [],
    talentInventory: [], weaponInventory: []
  };
  const add = (container,title,materials) => {
    const rows = [];
    for (const material of materials) {
      const id = idOf(material);
      if (!id || seen.has(id)) continue;
      seen.add(id);
      rows.push({
        id, name: String(material.name || '材料 '+id),
        rank: Number(material.rank) || 0
      });
    }
    if (rows.length) sections[container].push({title,rows});
  };
  add('basicInventory','摩拉', [{id:202,name:'摩拉',rank:3}]);
  if(entries.some(e=>e.plan?.source?.selectedCharacterId))add('basicInventory','角色经验材料',EXPERIENCE_BOOKS);
  if(entries.some(e=>e.plan?.source?.selectedWeaponId))add('basicInventory','武器经验材料',WEAPON_ORES);
  for (const entry of [...entries].sort((a,b)=>String(a.plan?.id||a.characterProfile?.id||a.weaponProfile?.id||'').localeCompare(String(b.plan?.id||b.characterProfile?.id||b.weaponProfile?.id||'')))) {
    const character=entry.characterProfile;
    const weapon=entry.weaponProfile;
    if (character) {
      const materials=character.materials || {};
      add('basicInventory','区域特产',[materials.spec]);
      add('basicInventory','首领材料',[materials.boss]);
      add('basicInventory','周本材料',[materials.weekly]);
      add('basicInventory','智识之冕',[materials.crown]);
      add('cultInventory','角色培养素材',materials.cult || []);
      add('talentInventory','天赋书',materials.books || []);
      add('talentInventory','角色突破石',materials.charGems || []);
    }
    if (weapon) {
      const materials=weapon.materials || {};
      add('weaponInventory','武器突破材料',materials.weapGems || []);
      add('cultInventory','培养素材',materials.matA || []);
      add('cultInventory','培养素材',materials.matB || []);
    }
  }
  const order=['摩拉','角色经验材料','武器经验材料','区域特产','首领材料','周本材料','智识之冕','天赋书','角色突破石','武器突破材料'];
  for(const [key,groups] of Object.entries(sections)){
    const priority=title=>key==='cultInventory'?0:Math.max(0,order.indexOf(title));
    for(const group of groups)group.rows.sort((a,b)=>Number(a.id)-Number(b.id));
    groups.sort((a,b)=>priority(a.title)-priority(b.title)||Number(a.rows[0].id)-Number(b.rows[0].id));
  }
  return sections;
}

export function planMaterialUsage(entries) {
  const result = new Map();
  for (const entry of entries) {
    const catalog = collectInventoryCatalog([entry]);
    const ids = new Set(Object.values(catalog)
      .flatMap(groups => groups.flatMap(group => group.rows.map(row => row.id))));
    for (const id of ids) result.set(id, (result.get(id) || 0) + 1);
  }
  return result;
}

export function materialContributions(entries,state=null){
  const result=new Map();
  const counts=new Map(),ordinals=new Map();
  for(const {plan} of entries){
    const id=String(plan?.source?.selectedWeaponId||'');
    if(id)counts.set(id,(counts.get(id)||0)+1);
  }
  for(const entry of entries){
    const goal=entry.plan;
    const weaponId=String(goal?.source?.selectedWeaponId||'');
    let name=goal?.source?.selectedCharacterName||goal?.source?.selectedWeaponName||'培养目标';
    if(weaponId){
      const ordinal=(ordinals.get(weaponId)||0)+1;
      ordinals.set(weaponId,ordinal);
      const actual=state?weaponOrdinal(state,goal.weaponInstanceId):ordinal;
      const total=state?state.weaponInstances.filter(w=>w.weaponId===weaponId).length:counts.get(weaponId);
      if(total>1&&actual>0)name+=` #${actual}`;
    }
    if(goal.enabled===false||goal.completed===true)continue;
    const character=Boolean(goal.source?.selectedCharacterId);
    const weapon=Boolean(goal.source?.selectedWeaponId);
    if(character&&!entry.characterProfile||weapon&&!entry.weaponProfile)continue;
    let built;try{built=buildNanokaDemand({config:goal.config,
      characterProfile:entry.characterProfile,weaponProfile:entry.weaponProfile,
      parts:{character,weapon}});}catch{continue;}
    for(const row of built.groups.flatMap(g=>g.rows)){
      if(!row.count)continue;
      const id=String(row.id),items=result.get(id)||[];
      items.push({goalId:goal.id,name,count:row.count});result.set(id,items);
    }
  }
  return result;
}

// Presentation derives from the existing deficit allocation; it never recalculates it.
export function singleGoalRows(group){
  const needsFarming=group.rows.some(row=>row.lack>0);
  return group.rows.filter(row=>row.count>0||row.lack>0).map(row=>({
    ...row,status:row.lack>0?'deficit':group.family&&needsFarming&&group.rows.some(lower=>lower.rank<row.rank&&lower.lack>0)&&row.stock<row.count?'craftPending':'satisfied'
  }));
}

export function materialDisplayRows(group){
  const rows=group.rows;
  if(!group.family)return rows.filter(r=>r.count>0||r.lack>0).map(r=>({...r,displayNeed:r.count,craftable:0}));
  const need=rows.map(r=>r.count),planned=rows.map(()=>0),actual=rows.map(()=>0);
  for(let i=rows.length-1;i>0;i--){planned[i]=Math.max(0,need[i]-rows[i].stock-rows[i].lack);need[i-1]+=3*planned[i];}
  for(let i=0;i<rows.length-1;i++)actual[i+1]=Math.min(planned[i+1],Math.floor(Math.max(0,rows[i].stock+actual[i]-rows[i].count)/3));
  return rows.map((r,i)=>({...r,displayNeed:need[i],craftable:actual[i]})).filter(r=>r.displayNeed>0||r.lack>0);
}

function moraUnit(value){return value>=100000000?{factor:100000000,unit:'亿'}:value>=1000?{factor:10000,unit:'万'}:{factor:1,unit:''};}
function moraPrecision(value,factor){const n=value/factor;return factor===1?0:factor===10000?(n<10?1:0):n<10?2:n<100?1:0;}
function moraNumber(value,factor,precision,round=Math.round){if(factor===1)return String(value);const scale=10**precision;return String(round(value/factor*scale)/scale);}
export function formatMaterialQuantity(id,value){if(String(id)!=='202')return String(value);const {factor,unit}=moraUnit(value);return moraNumber(value,factor,moraPrecision(value,factor))+unit;}
export function formatMoraProgress(stock,need,{unknown=false,minimum=false,satisfied=false}={}){
  const {factor,unit}=moraUnit(need),precision=moraPrecision(need,factor);
  const denom=moraNumber(need,factor,precision,Math.ceil);
  const current=unknown&&!satisfied?'—':(minimum&&!satisfied?'≥':'')+(satisfied?denom:moraNumber(stock,factor,precision,Math.floor));
  return current+'/'+denom+unit;
}
export function materialPresentation(item,{unknown=false,minimum=false}={}){
  const {stock,displayNeed,craftable=0,lack=0}=item;
  const status=stock>=displayNeed?'satisfied':craftable>0&&stock+craftable>=displayNeed&&lack===0?'craftable':unknown?'unknown':'shortage';
  const prefix=minimum&&status!=='satisfied'?'≥':'';
  const text=String(item.id)==='202'?formatMoraProgress(Math.min(stock,displayNeed),displayNeed,{unknown,minimum,satisfied:status==='satisfied'}):(unknown&&status!=='satisfied'?'—':prefix+Math.min(stock,displayNeed))+'/'+displayNeed;
  return {status,text};
}
