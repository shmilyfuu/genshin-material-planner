import test from 'node:test';
import assert from 'node:assert/strict';
import {CHARACTER_EXP,experienceSegments,characterExperience} from '../wwwroot/character-exp.mjs';
import {calcTieredDeficit,normalizeState} from '../wwwroot/core.mjs';
import {materialDisplayRows} from '../wwwroot/multi-planner.mjs';
test('character experience table and cap rounding',()=>{assert.equal(CHARACTER_EXP.length,90);assert.equal(CHARACTER_EXP[89],8362650);assert.deepEqual(experienceSegments([1,20]),[121]);assert.deepEqual(experienceSegments([19,21]),[14,15]);});
const goal=(range,id='1')=>({plan:{id,source:{selectedCharacterId:id},config:{charLevel:range}}});
test('experience stocks are shared without double counting',()=>{const entries=[goal([1,20]),goal([1,20],'2')];const result=characterExperience(entries,{'104003':'6','104001':'1'});assert.equal(result.total,242);assert.equal(result.covered,121);assert.equal(result.lack,121);assert.deepEqual(characterExperience(entries.reverse(),{'104003':'6','104001':'1'}),result);});
test('display craftability does not change optimal deficit',()=>{const rows=[{count:15,stock:30},{count:10,stock:5}];const calc=calcTieredDeficit(rows.map(r=>r.count),rows.map(r=>r.stock));const display=materialDisplayRows({family:true,rows:rows.map((r,i)=>({...r,lack:calc.optimal[i]}))});assert.deepEqual(display.map(r=>r.displayNeed),[30,10]);assert.deepEqual(display.map(r=>r.craftable),[0,5]);assert.deepEqual(display.map(r=>r.lack),calc.optimal);});
test('exact character level persists through normalization',()=>{const state=normalizeState({plannerSchema:2,plans:[{id:'a',config:{charLevel:[63,90]},source:{selectedCharacterId:'1'}}]});assert.deepEqual(state.plans[0].config.charLevel,[63,90]);});

test('reserve large books before smaller books across separate goals',()=>{const result=characterExperience([goal([22,23]),goal([10,11],'2')],{'104003':'1','104002':'1','104001':'1'});assert.equal(result.total,24);assert.equal(result.covered,24);assert.equal(result.lack,0);assert.deepEqual(result.used,[1,1,1]);});
test('replace excess large book by smaller available book to reduce Mora',()=>{const result=characterExperience([goal([1,2])],{'104003':'1','104001':'1'});assert.deepEqual(result.used,[1,0,0]);assert.equal(result.mora,200);});
