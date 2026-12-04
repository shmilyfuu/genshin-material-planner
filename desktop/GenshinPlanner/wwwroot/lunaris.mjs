import {iconUrl,itemIconUrl,parseWeaponDetail} from './hakushin.mjs';

const quality={QUALITY_WHITE:1,QUALITY_GREEN:2,QUALITY_BLUE:3,QUALITY_PURPLE:4,QUALITY_ORANGE:5};
const rank=v=>quality[v]||0;
export function lunarisVersion(value){
 const version=String(value?.version||'');
 if(!/^\d+\.\d+(?:\.\d+)?$/.test(version))throw Error('Lunaris 版本清单无效');
 return version;
}
// Provider build numbers can differ; compare game major/minor, not beta build counters.
export function olderGameVersion(a,b){
 const x=String(a).split('.').map(Number),y=String(b).split('.').map(Number);
 return y.length>=2&&(x[0]<y[0]||(x[0]===y[0]&&x[1]<y[1]));
}
export function lunarisCatalog(raw,kind,version){
 const rows=Object.entries(raw||{}).filter(([id])=>/^\d+$/.test(id)).map(([id,v])=>{
   const character=kind==='character',name=v.chsName||v.znName;
   const icon=character?String(v.CoopImg||'').replace(/^UI_CoopImg_/,'UI_AvatarIcon_'):v.weaponIcon;
   const rarity=character?rank(v.qualityType):Number(id[2]);
   if(!name||!icon||rarity<1||rarity>5||!v.weaponType)throw Error('Lunaris 目录字段缺失：'+id);
   return {id,name,en:v.enName||'',goodKey:v.enName||'',icon:iconUrl(icon),rarity,element:character?v.element||'':'',weaponType:v.weaponType,sourceTag:'',version,provider:'lunaris'};
 });
 if(!rows.length)throw Error('Lunaris 目录为空');
 return rows;
}
function mat(id,count,items){
 const info=items[id];const n=Number(count),r=rank(info?.qualityType);
 if(!/^\d+$/.test(String(id))||!info?.chsName||!r||!Number.isSafeInteger(n)||n<=0)throw Error('Lunaris 材料资料无效：'+id);
 return {id:String(id),name:info.chsName,rank:r,total:n,icon:itemIconUrl(id)};
}
function group(raw,items,divisor=1){
 if(!raw||typeof raw!=='object'||Array.isArray(raw))throw Error('Lunaris 材料分组缺失');
 return Object.entries(raw).map(([id,count])=>mat(id,Number(count)/divisor,items)).sort((a,b)=>a.rank-b.rank||Number(a.id)-Number(b.id));
}
function series(raw,items,totals,divisor=1){
 const result=group(raw,items,divisor);
 if(result.length!==totals.length||result.some((v,i)=>v.total!==totals[i]))throw Error('Lunaris 材料等级或数量不匹配');
 return result;
}
export function lunarisCharacter(raw,row,items){
 if(raw?.info?.name!==row.name)throw Error('Lunaris 角色名称不匹配：'+row.id);
 const a=raw.ascension,t=raw.skills?.leveling;
 if(!a||!t)throw Error('Lunaris 角色材料缺失：'+row.id);
 const charGems=series(a.elemental,items,[1,9,9,6]),cult=series(a.worldmonster,items,[18,30,36]);
 const books=series(t.books,items,[3,21,38],3);
 const talentCult=series(t.worldmonster,items,[6,22,31],3);
 if(talentCult.some((m,i)=>m.id!==cult[i].id))throw Error('Lunaris 角色天赋怪物材料不匹配');
 const spec=series(a.speciality,items,[168])[0],boss=series(a.elitemonster,items,[46])[0],weekly=series(t.weekly,items,[6],3)[0],crown=series(t.crown,items,[1],3)[0];
 return {kind:'character',id:row.id,name:row.name,icon:iconUrl(raw.icons?.forward||row.icon),rarity:row.rarity,element:row.element,sourceTag:row.sourceTag,version:row.version,materials:{spec,boss,weekly,crown,books,cult,charGems},warnings:[]};
}
export function lunarisWeapon(raw,row,items){
 if(!raw||raw.chsName!==row.name||!Array.isArray(raw.ascension))throw Error('Lunaris 武器材料缺失：'+row.id);
 const mats=raw.ascension.filter(v=>v.icon!=='UI_ItemIcon_202').map(v=>{
   const id=String(v.icon||'').match(/^UI_ItemIcon_(\d+)$/)?.[1];
   const m=mat(id,v.count,items);return {id:m.id,name:m.name,rank:m.rank,count:m.total};
 });
 const profile=parseWeaponDetail({name:row.name,rarity:row.rarity,icon:row.icon,weapon_type:row.weaponType,materials:[{mats}]},row);
 if(profile.warnings.length)throw Error('Lunaris 武器材料未通过验证：'+row.name+' · '+profile.warnings.join('、'));
 return profile;
}
