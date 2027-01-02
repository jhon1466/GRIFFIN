import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
  activeSet, applyPreset, attribute, dolls, isMax, pool, sample, setEffects, setPieceValues, totals, universal, value, weapon, weaponTypes,
} from '../src/components/attachmentModel.ts';
import { effectDescription, recommendationNote, selectionNote, universalNote } from '../src/components/attachmentDescriptions.ts';
const catalog = JSON.parse(readFileSync(new URL('../src/data/gm-catalog.json',import.meta.url),'utf8'));

test('set bonuses and recommendation notes cover all languages and retain the original values', () => {
  const values = text => (text.match(/\d+%?/g) ?? []).sort();
  for (const lang of ['zh', 'en', 'es', 'ja', 'ko']) {
    function check(text, original) {
      assert.ok(text.trim());
      assert.equal(text === original, lang === 'zh', lang + ' / ' + original);
    }
    check(universalNote(lang, universal), universal.context);
    for (const set of setEffects) {
      const text = effectDescription(lang, set);
      check(text, set.description);
      assert.deepEqual(values(text), values(set.description), lang + ' / ' + set.name);
    }
    for (const doll of dolls) {
      check(recommendationNote(lang, doll), doll.community.context);
      check(selectionNote(lang, doll), doll.community.selection);
    }
  }
});

test('71 supported dolls, no unreleased ID, unique sets and part assignments', () => {
  assert.equal(dolls.length, 71);
  assert.equal(new Set(dolls.map(d => d.gunId)).size, 71);
  assert.ok(dolls.every(d => d.gunId !== 1091 && catalog.characters.some(e => e.id===d.gunId)));
  assert.equal(new Set(setEffects.map(e => e.effectId)).size,16);
  assert.equal(weaponTypes.length,7);
  for (const w of weaponTypes) {
    assert.deepEqual(w.parts.map(p => p.affixCount), [4,3,3,3]);
    assert.deepEqual(w.parts.map(p => pool(p).length), [8,7,7,7]);
    assert.deepEqual(w.parts.map(p => p.hasSet),[false,true,true,true]);
  }
});

test('the two doll presets change values only and keep each kit, slot and chosen affix', () => {
  for (const d of dolls) for (const m of ['universal','official','community']) {
    const max=applyPreset(sample(d,m),d,m,m==='universal'?3:d[m].effectId);
    const initial=setPieceValues(max,'baseValues');
    assert.ok(initial.every(p=>!isMax(p)));
    assert.ok(max.every(isMax));
    for(const {rolls} of initial) for (const r of rolls) {
      const tiers=attribute(r.propertyId).standardBaseRolls;
      assert.equal(r.base,tiers[Math.floor(tiers.length/2)]);
      assert.equal(r.calibration,0);
    }
    assert.deepEqual(setPieceValues(initial,'maxValues'),max);
  }
});

test('all 213 presets are legal, independent of the example, and reach actual caps', () => {
  for(const d of dolls) {
    assert.equal(d.official.officialAffixIds,null);
    assert.equal(d.official.assembledAffixRef,d.community.affixRef);
    for (const m of ['universal','official','community']) {
      const before=sample(d,m);
      assert.ok(!before.some(isMax));
      const set=m==='universal'?3:d[m].effectId;
      assert.ok(setEffects.some(s=>s.effectId===set));
      const all=applyPreset(before,d,m,set);
      assert.equal(all[0].effectId,null);
      assert.equal(activeSet(all),set);
      assert.ok(all.every(isMax));
      all.forEach((a,i) => {
        const part=weapon(d).parts[i];
        assert.equal(a.rolls.length,part.affixCount);
        assert.equal(new Set(a.rolls.map(r=>r.propertyId)).size,part.affixCount);
        for (const r of a.rolls) {
          assert.ok(pool(part).some(p=>p.propertyId===r.propertyId));
          assert.ok(attribute(r.propertyId).standardBaseRolls.includes(r.base));
          assert.equal(r.calibration,2000);
          assert.equal(value(r),attribute(r.propertyId).maxFinal);
        }
        const one=applyPreset(before,d,m,set,i);
        for(let j=0;j<4;j++) assert.deepEqual(one[j],i===j?all[j]:before[j]);
      });
      assert.deepEqual(before,sample(d,m));
    }
  }
});

test('Qiongjiu, mixed set changes and non-DPS substat profiles', () => {
  const d=dolls.find(d=>d.gunId===1027);
  const all=applyPreset(sample(d,'universal'),d,'universal',3);
  assert.deepEqual(totals(all).map(t=>t.value),[456,288,600,150]);
  assert.equal(value({propertyId:29,base:26,calibration:100}),29);
  const mixed=applyPreset(all,d,'official',d.official.effectId,1);
  assert.equal(activeSet(mixed),null);
  assert.equal(activeSet(applyPreset(all,d,'official',d.official.effectId)),13);
  assert.equal(activeSet(applyPreset(all,d,'community',d.community.effectId)),8);
  const s=dolls.find(d=>d.gunId===1039);
  assert.deepEqual(totals(applyPreset(sample(s,'universal'),s,'community',s.community.effectId)).map(t=>t.id),[29,1,30,33]);
});
