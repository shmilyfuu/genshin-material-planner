import {safeEval} from './core.mjs';
export const EXPERIENCE_BOOKS=[{id:104001,name:'流浪者的经验',rank:2,units:1},{id:104002,name:'冒险家的经验',rank:3,units:5},{id:104003,name:'大英雄的经验',rank:4,units:20}];
export const ASC_MIN=[1,20,40,50,60,70,80],ASC_MAX=[20,40,50,60,70,80,90];
// Cumulative character experience at levels 1–90; https://genshin-impact.fandom.com/wiki/Character_EXP
export const CHARACTER_EXP=[0,1000,2325,4025,6175,8800,11950,15675,20025,25025,30725,37175,44400,52450,61375,71200,81950,93675,106400,120175,135050,151850,169850,189100,209650,231525,254775,279425,305525,333100,362200,392850,425100,458975,494525,531775,570750,611500,654075,698500,744800,795425,848125,902900,959800,1018875,1080150,1143675,1209475,1277600,1348075,1424575,1503625,1585275,1669550,1756500,1846150,1938550,2033725,2131725,2232600,2341550,2453600,2568775,2687100,2808625,2933400,3061475,3192875,3327650,3465825,3614525,3766900,3922975,4082800,4246400,4413825,4585125,4760350,4939525,5122700,5338925,5581950,5855050,6161850,6506450,6893400,7327825,7815450,8362650];
export function experienceSegments(range){
  if(!Array.isArray(range)||range.length!==2)return [];
  const [from,to]=range;if(!Number.isInteger(from)||!Number.isInteger(to)||from<1||to>90||to<=from)return [];
  const bounds=[from,...ASC_MAX.filter(n=>n>from&&n<to),to];
  return bounds.slice(1).map((level,i)=>Math.ceil((CHARACTER_EXP[level-1]-CHARACTER_EXP[bounds[i]-1])/1000));
}
export function characterExperience(entries,inventory){
  const need=entries.flatMap(({plan})=>plan?.enabled===false||plan?.completed||!plan?.source?.selectedCharacterId?[]:experienceSegments(plan.config?.charLevel)).sort((a,b)=>b-a);
  return allocateExperience(need,inventory,EXPERIENCE_BOOKS,200);
}
export function allocateExperience(need,inventory,materials,moraPerUnit){
  const total=need.reduce((a,b)=>a+b,0),remaining=[...need];
  const stock=materials.map(b=>Math.max(0,Math.floor(safeEval(inventory?.[b.id]))));
  const allocation=need.map(()=>[0,0,0]),unit=materials.map(b=>b.units);
  // Higher denominations have priority over smaller ones; allocate complete
  // books first, then assign spare books to the largest residual cap segments.
  // Reserving these segments before using smaller books avoids lost coverage.
  for(let k=2;k>=0;k--){
    for(let i=0;i<remaining.length;i++){
      const count=Math.min(stock[k],Math.floor(remaining[i]/unit[k]));
      stock[k]-=count;allocation[i][k]+=count;remaining[i]-=count*unit[k];
    }
    const indices=remaining.map((_,i)=>i).filter(i=>remaining[i]>0).sort((i,j)=>remaining[j]-remaining[i]);
    for(const i of indices){
      if(!stock[k])break;
      stock[k]--;allocation[i][k]++;remaining[i]=Math.max(0,remaining[i]-unit[k]);
    }
  }
  // Replace overflow with unused smaller books whenever the same segment can
  // be fully satisfied at a lower experience (and Mora) cost.
  for(let i=0;i<need.length;i++){
    const a=allocation[i];let supplied=a.reduce((sum,n,k)=>sum+n*unit[k],0);
    for(let k=2;k>0;k--){
      while(a[k]>0&&supplied>need[i]){
        const gap=Math.max(0,need[i]-(supplied-unit[k]));
        let best=null;
        const maxMedium=k===2?Math.min(stock[1],Math.floor((unit[k]-1)/unit[1])):0;
        for(let medium=0;medium<=maxMedium;medium++){
          const small=Math.max(0,gap-medium*unit[1]),cost=small+medium*unit[1];
          if(small>stock[0]||cost>=unit[k])continue;
          if(!best||cost<best.cost||(cost===best.cost&&medium>best.medium))best={small,medium,cost};
        }
        if(!best)break;
        a[k]--;stock[k]++;a[0]+=best.small;stock[0]-=best.small;
        if(k===2){a[1]+=best.medium;stock[1]-=best.medium;}
        supplied+=best.cost-unit[k];
      }
    }
  }
  const used=[0,0,0];for(const a of allocation)for(let k=0;k<3;k++)used[k]+=a[k];
  const covered=allocation.reduce((sum,a,i)=>sum+Math.min(need[i],a.reduce((n,count,k)=>n+count*unit[k],0)),0);
  const lack=total-covered,usedUnits=used.reduce((sum,n,k)=>sum+n*unit[k],0);
  return {total,covered,lack,used,mora:(usedUnits+lack)*moraPerUnit};
}

// Display integer Hero's Wit equivalents without concealing a positive shortage.
export function experienceBookProgress({total,lack}){const required=Math.ceil(total/20),missing=Math.ceil(lack/20);return {required,covered:Math.max(0,required-missing),missing};}
