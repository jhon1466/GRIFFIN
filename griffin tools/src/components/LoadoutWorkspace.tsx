import { For, Show, createMemo, createSignal, type JSX } from 'solid-js';
import { Boxes, Check, ChevronDown, ChevronRight, ChevronsUp, Package, Search, SlidersHorizontal, Undo2, CornerDownRight } from 'lucide-solid';
import type { Language } from '../i18n';
import { catalogName, type CatalogEntry, type LocalCatalog } from './localCatalog';
import { availableWeapons, batchPayload, singlePayload, type LoadoutSnapshot, type LiveReview } from './loadoutApi';
import { createLoadoutSession, type LoadoutReview } from './loadoutSession';
import { matches, normalize, type AccountSnapshot, type PlanStep, type DollDraft } from './localOpsModel';
import { signatures } from './localEquipment';
import { PresetNumber } from './DollEditor';
import type { QuickPartsControls } from './QuickHome';
import { rewardText } from './DollRewards';
import { Modal, PieceEditor, type createAttachmentWorkspace } from './AttachmentPanel';
import { attachmentText, statText, partText, type Label } from './attachmentText';
import { MOD_POWER_NAMES } from './attachmentNames';
import {
  activeSet, effect, format, isMax, setPieceValues, totals, value, weapon, weaponTypes, type Doll, type Draft, type Mode,
} from './attachmentModel';
import {
  prepareBatch, pendingParts, addWeapon, applyKit, bulkKits, compatible, linked, makeKit, models, preferred,
  maxWeapon, validStats, type WeaponStats,
  reusable, supported, type BatchSettings, type Destination, type Instance, type Kit, type Model,
} from './loadoutModel';
import '../styles/loadouts.css';

const modes: Mode[] = ['official', 'community', 'universal'];
const destinations: Destination[] = ['equip', 'install', 'store'];
const shared = models.filter(m => linked(m).length > 1);
type Window = 'pick' | 'plan' | 'inventory' | 'tune';
type PartValues = 'maxValues' | 'baseValues' | 'tune';

export function createLoadoutWorkspace(
  w: ReturnType<typeof createAttachmentWorkspace>,
  props: { language: Language; catalog: LocalCatalog; offlinePreview?: boolean },
  art: (e: CatalogEntry) => JSX.Element,
  syncAccount: (snapshot:AccountSnapshot) => void,
) {
  const t = (key: Label) => attachmentText(props.language, key);
  const byId = createMemo(() => new Map(props.catalog.weapons.map(e => [e.id, e])));
  const people = createMemo(() => new Map(props.catalog.characters.map(e => [e.id, e])));
  const person = (d: Doll) => {
    const row = people().get(d.gunId);
    return row ? catalogName(row, props.language) : d.name;
  };
  const name = (m: Model) => {
    const row = byId().get(m.id);
    return row ? catalogName(row, props.language) : '#' + m.id;
  };
  const setName = (id: number | null) => id ? MOD_POWER_NAMES[props.language][effect(id).powerIdForPlan201] : t('mixed');
  const label = (d: Doll, m: Model) => m.id !== preferred(d) ? t('selected')
    : signatures.has(d.gunId) ? t('signature') : t('fallback');
  const [dialog, show] = createSignal<Window>();
  const [mode, setMode] = createSignal<Mode>('official');
  const [choices, setChoices] = createSignal<Record<number, number>>({});
  const [selection, setSelection] = createSignal<Record<number, number>>({});
  const [preset, setPreset] = createSignal<Record<number, Mode>>({});
  const [destination, setDestination] = createSignal<Destination>('equip');
  const simulate = props.offlinePreview === true;
  const [snapshot, setSnapshot] = createSignal<LoadoutSnapshot>();
  const session = createLoadoutSession();
  const current = session.current;
  const state = createMemo(() => snapshot() ? availableWeapons(snapshot()!) : current().armory);
  const starterIds = () => Object.keys(snapshot()?.starters ?? {}).map(Number);
  const withStarters = createMemo(() => snapshot() ? availableWeapons(snapshot()!, starterIds()) : state());
  const starterCount = () => withStarters().items.length - state().items.length;
  const skipped = (withDolls?: boolean) => {
    const account = snapshot();
    return account ? account.weapons.length - state().items.length +
      (withDolls ? starterIds().length - starterCount() : 0) : 0;
  };
  const batchState = (withDolls?: boolean) => withDolls ? withStarters() : state();
  const startsWith = (id:number) => snapshot()?.starters[id] ? [id] : [];
  const pending = createMemo(() => pendingParts(state()));
  const pendingCount = () => snapshot()?.pending ?? (pending().fitted + pending().loose);
  const allowed = createMemo(() => compatible(w.doll()));
  const model = createMemo(() => allowed().find(m => m.id === selection()[w.doll().gunId]) ?? allowed()[0]);
  const copy = () => reusable(state(), model().id, w.doll().gunId);
  const close = () => show(undefined);
  const describe = (stats: WeaponStats) => 'Lv.' + stats.level + ' · ' + t('refine') + ' ' + stats.tier;
  const [levels, setLevels] = createSignal<Record<string,{level:string; tier:number}>>({});
  const key = () => w.doll().gunId + '-' + model().id;
  const settings = () => levels()[key()] ?? {level:String(maxWeapon.level), tier:maxWeapon.tier};
  const configured = (): WeaponStats => ({level:Number(settings().level), tier:settings().tier});
  function setTraining(change: { level?: string; tier?: number }) {
    const next = {...settings(), ...change};
    setLevels(all => ({...all, [key()]:next}));
  }
  const [viewLoose, setLoose] = createSignal(false);
  const [batchSettings, setBatchSettings] = createSignal<BatchSettings>();
  const [dollParts, selectDollParts] = createSignal<number>();
  const [dollDestination, targetDoll] = createSignal<Destination>('equip');
  const [dollSettings, setDollSettings] = createSignal<Partial<Record<Mode, {values: PartValues; draft?: Draft}>>>({});
  const dollMode = (d: Doll): Mode => preset()[d.gunId] ?? 'official';
  const dollValues = (d: Doll) => dollSettings()[dollMode(d)]?.values ?? 'maxValues';
  function dollKit(d: Doll, model: Model): Kit {
    const mode = dollMode(d);
    const kit = makeKit(model, d, mode, {draft: dollSettings()[mode]?.draft});
    const values = dollValues(d);
    if (values === 'tune' || (values === 'maxValues' && kit.mode !== 'draft')) return kit;
    return {...kit, pieces: setPieceValues(kit.pieces, values)};
  }
  const includeFor = (id:number) => dollParts() === id;
  function clearDoll() {
    if (dialog() === 'tune') close();
    selectDollParts(undefined);
    targetDoll('equip');
    setDollSettings({});
  }
  function selectAccount(uid:string) {
    close();
    return session.select(uid);
  }
  function confirm(plan: LoadoutReview, steps:PlanStep[]) {
    const account = session.confirm(plan, steps, props.catalog);
    setLoose(!!plan.loose);
    if (plan.recent.length || plan.loose || plan.armory !== plan.before.armory) show('inventory');
    return account;
  }
  function sync(snapshot?: LoadoutSnapshot) {
    close();
    clearDoll();
    setSnapshot(snapshot);
  }
  const plansFor = (settings: BatchSettings) =>
    settings.copies || settings.parts ? bulkKits(mode(), choices()) : [];
  function reviewBatch(settings: BatchSettings) {
    const before = batchState(settings.addDolls);
    const start = before.items.length;
    const plans = plansFor(settings);
    const result = prepareBatch(before, plans, settings);
    const count = result.items.length - start;
    const returned = (result.loose.length - state().loose.length) * 4;
    const summary: string[] = [];
    if (count) summary.push(t('newWeapons') + ' × ' + count + ' · ' + describe(result.items[start]));
    if (settings.parts) {
      if (state().items.length) summary.push(t('heldWeapons') + ' × ' + state().items.length);
      if (start > state().items.length) summary.push(t('starterWeapons') + ' × ' + (start - state().items.length));
      summary.push(t(mode()) + ' · ' + t(settings.maxParts ? 'fullParts' : 'standardParts') + ' × ' + result.items.length * 4);
      if (returned) summary.push(t('oldParts') + ' × ' + returned);
      if (skipped(settings.addDolls)) summary.push(t('skipped') + ' × ' + skipped(settings.addDolls));
    } else if (count) summary.push(t('noParts'));
    if (settings.ownedParts) summary.push(t('ownedParts') + ' × ' + pendingCount());
    const lines = [...summary];
    if (settings.parts || settings.ownedParts) lines.splice(count ? 1 : 0, 0, t('batch'));
    if (settings.ownedParts) lines.push(t('keepRolls'));
    if (settings.parts) {
      if (!settings.maxParts) lines.push(t('baseHint'));
      lines.push(t('perCopy'));
      if (mode() === 'official') lines.push(t('officialNote'));
      if (mode() !== 'universal') {
        const unlinked = result.items.filter(k => !k.reference).length;
        if (unlinked) lines.push(unlinked + ' × ' + t('unlinked'));
        for (const m of shared) {
          const ref = result.items.find(k=>k.model.id === m.id)?.reference;
          if (ref) lines.push(name(m) + ' → ' + person(ref));
        }
      }
    }
    if (!simulate) {
      const source = snapshot()!;
      return {source, payload:batchPayload(source, plans, settings, settings.addDolls ? starterIds() : []),
        summary:lines.join('\n')} satisfies LiveReview;
    }
    const recent = result.items.filter((item, i) => i >= start || item.pieces !== state().items[i].pieces);
    return session.prepare(result, lines.join('\n'), [t('batchDone'), ...summary].join(' · '),
      recent.map(i=>i.serial), settings.ownedParts && !recent.length && pending().loose > 0);
  }
  function outcome(d: Doll, m: Model, to: Destination) {
    const hint = t(to === 'equip' ? 'equipHint' : to === 'install' ? 'installHint' : 'storeHint');
    return hint.replace('{weapon}', name(m)).replace('{doll}', person(d));
  }
  function DestinationChoices(p: { value: Destination; change: (to: Destination) => void }) {
    return <div class="wl-field wl-destination">
      <span>{t('fitChoice')}</span>
      <div class="wl-modes" role="group" aria-label={t('fitChoice')}>
        <For each={destinations}>{to =>
          <button type="button" data-destination={to} aria-pressed={p.value === to}
            onClick={() => p.change(to)}>{t(to)}</button>}
        </For>
      </div>
    </div>;
  }
  function ResultHint(p: { doll: Doll; model: Model; to: Destination }) {
    return <div class="wl-outcome" role="status"><CornerDownRight size={14}/>
      <span>{outcome(p.doll, p.model, p.to)}</span>
    </div>;
  }
  function reviewKit(kit: Kit, to: Destination, stats: WeaponStats, fresh = false, values?: PartValues, starters: number[] = []) {
    const d = kit.reference!;
    const before = starters.length ? availableWeapons(snapshot()!, starters) : state();
    const old = fresh ? undefined : reusable(before,kit.model.id,d.gunId);
    const loose = to === 'store';
    // A checked signature is one explicit new weapon, independent of where its parts go.
    const lines = [person(d) + ' · ' + t(to), outcome(d, kit.model, to)];
    if (!loose || fresh) {
      const target = !old ? t('new') : old.serial < 0 ? t('starterWeapons') : t('reuse') + ' #' + old.serial;
      const prior = !simulate && old && (old.level !== stats.level || old.tier !== stats.tier) ? describe(old) + ' → ' : '';
      lines.push([...(loose ? [name(kit.model)] : []), target, prior + describe(stats)].join(' · '));
    }
    lines.push([t(kit.mode === 'draft' ? 'asDraft' : kit.mode), setName(activeSet(kit.pieces)), t('parts') + ' × 4',
      ...(values ? [t(values)] : [])].join(' · '));
    if (values === 'baseValues') lines.push(t('baseHint'));
    if (kit.mode === 'official') lines.push(t('officialNote'));
    const parts = weaponTypes.find(a=>a.weapon===kit.model.type)!.parts;
    kit.pieces.forEach((piece,i) => lines.push(partText(props.language,parts[i]) + ' · ' +
      (piece.effectId ? setName(piece.effectId) : t('solo')) + '  ' + piece.rolls.map(r=>
        statText(props.language,r.propertyId) + ' +' + format(r.propertyId,value(r))).join(' / ')));
    const attached = old?.attached ?? old?.pieces.length;
    if (!loose && attached) lines.push(t('oldParts') + ' × ' + attached);
    if (!simulate) {
      const source = snapshot()!;
      return {source, payload:singlePayload(source, kit, to, stats, fresh, starters),
        summary:lines.join('\n')} satisfies LiveReview;
    }
    const base = loose && fresh ? addWeapon(state(),kit.model,d,stats) : state();
    const result = applyKit(base,kit,to,stats,fresh);
    const message = loose ? t('inStorage') + ' × 4' : [
      to === 'equip' ? person(d) + ' · ' + t('equipped') : t('attached'),
      name(kit.model), (old ? t('reuse') : t('new')) + ' · ' + describe(stats),
      ...(old?.pieces.length ? [t('moved') + ' × 4'] : []),
    ].join(' / ');
    return session.prepare(result, lines.join('\n'), message, loose && !fresh ? [] : [old?.serial ?? result.items.length],loose);
  }
  function reviewDoll(id:number, draft:DollDraft) {
    const d = supported.get(id);
    if (!d) return;
    const weapon = models.find(m=>m.id===preferred(d))!;
    const fresh = !!draft.tier && signatures.has(id);
    const stats = fresh ? {level:draft.weaponLevel, tier:draft.tier} : maxWeapon;
    if (includeFor(id)) return reviewKit(dollKit(d, weapon), dollDestination(), stats, fresh, dollValues(d), startsWith(id));
    if (!simulate) return;
    if (!fresh) return session.prepare(state(), '', '', []);
    const result = addWeapon(state(),weapon,d,stats);
    const text = [t('grantWeapon'),name(weapon),describe(stats)].join(' · ');
    return session.prepare(result,t('noParts'),text,[result.items.length]);
  }
  const missingDoll = () => destination() === 'equip' && !!snapshot()?.starters[w.doll().gunId];
  const invalid = () => missingDoll() || (destination() !== 'store' && !validStats(configured()));
  function reviewEditor() {
    if (invalid()) return;
    const kit = makeKit(model(), w.doll(), w.mode(), {
      draft: w.useDraft() ? w.draft() : undefined, setId: w.target(),
    });
    return reviewKit(kit,destination(),destination() === 'store' ? maxWeapon : configured());
  }
  function WeaponArt(p: { item: Model }) {
    return <span class="wl-art"><Show when={byId().get(p.item.id)} keyed>{art}</Show></span>;
  }
  function Modes(p: { value: Mode; change: (mode: Mode) => void }) {
    return <div class="wl-modes" role="group" aria-label={t('presetParts')}>
      <For each={modes}>{m =>
        <button aria-pressed={p.value === m} onClick={() => p.change(m)}>{t(m)}</button>}
      </For>
    </div>;
  }
  function StockButton() {
    if (!simulate) return null;
    return <button class="wl-stock" disabled={!session.active()} onClick={() => { setLoose(!state().items.length && !!state().loose.length); show('inventory'); }}>
      <Package size={15}/>{t('inventory')}<Show when={state().items.length}>{' · ' + state().items.length}</Show>
    </button>;
  }
  function Quick(p: QuickPartsControls) {
    const copies = () => p.options.weapons && /^([1-9]|10)$/.test(p.copies) ? Number(p.copies) : 0;
    const added = () => models.length * copies();
    const held = () => state().items.length + (p.addDolls ? starterCount() : 0);
    const canFit = () => !!held() || p.options.weapons;
    const enabled = () => p.selection.parts && canFit();
    const ready = () => !p.options.weapons || copies() > 0;
    return (
      <section class="wl-quick">
        <div class="wl-caption"><Boxes size={18}/><b>{t('batch')}</b><Show when={simulate}><small>{t('offline')}</small></Show>
          <button type="button" class="wl-fill" disabled={!canFit() && !pendingCount()} title={t('configOnly')}
            onClick={() => p.change({parts:canFit(), maxParts:true, ownedParts:pendingCount() > 0})}>
            <ChevronsUp size={14}/>{t('maxParts')}
          </button>
        </div>
        <label class="lo-checkbox wl-include" data-option="parts"><input type="checkbox" checked={enabled()} disabled={!canFit()}
          onChange={e=>p.change({...p.selection, parts:e.currentTarget.checked})}/>{t('fitAll')}</label>
        <Show when={enabled()}>
          <div class="wl-modes wl-quality" role="group" aria-label={t('partValues')}>
            <button aria-pressed={!p.selection.maxParts} onClick={() => p.change({...p.selection,maxParts:false})}>{t('standardParts')}</button>
            <button aria-pressed={p.selection.maxParts} onClick={() => p.change({...p.selection,maxParts:true})}>{t('fullParts')}</button>
          </div>
          <Show when={!p.selection.maxParts}><p>{t('baseHint')}</p></Show>
          <div class="wl-quick-body"><Modes value={mode()} change={setMode}/></div>
          <Show when={mode() === 'official'}><p>{t('officialNote')}</p></Show>
          <div class="wl-qty" role="status">
            {t('heldWeapons')} <strong>× {state().items.length}</strong>
            <Show when={p.addDolls && starterCount()}> · {t('starterWeapons')} <strong>× {starterCount()}</strong></Show>
            {' · '}{t('newWeapons')} <strong>× {ready() ? added() : '—'}</strong>
            <span>{t('fittedParts')} <strong>× {ready() ? (held() + added()) * 4 : '—'}</strong></span>
          </div>
          <Show when={held()}><p>{t('perCopy')}</p></Show>
          <Show when={skipped(p.addDolls)}><p>{t('skipped')} × {skipped(p.addDolls)}</p></Show>
        </Show>
        <Show when={pendingCount() > 0}>
          <label class="lo-checkbox wl-include" data-option="ownedParts" title={t('keepRolls')}>
            <input type="checkbox" checked={p.selection.ownedParts}
              onChange={e=>p.change({...p.selection, ownedParts:e.currentTarget.checked})}/>
            {t('ownedParts')}<strong>× {pendingCount()}</strong>
          </label>
          <Show when={p.selection.ownedParts}><p>{t('keepRolls')}</p></Show>
        </Show>
        <Show when={!canFit() && !pendingCount()}><p>{t('noPending')}</p></Show>
        <div class="wl-buttons">
          <Show when={enabled()}><button class="wl-edit-kit" disabled={!ready()} onClick={() => {
            setBatchSettings({...p.selection, addDolls:p.addDolls, copies:copies(), refine:p.options.refine, weaponLevel:p.options.weaponLevel});
            show('plan');
          }}>{t('checkPlan')}<ChevronRight size={14}/></button></Show>
          <StockButton/>
        </div>
      </section>
    );
  }
  function DollTuner(p: { doll: Doll }) {
    const d = p.doll;
    const mode = dollMode(d);
    const parts = weapon(d).parts;
    const model = models.find(m => m.id === preferred(d))!;
    // Edits stay in this modal until saved. The full attachment workspace is independent.
    const [pieces, edit] = createSignal(dollKit(d, model).pieces);
    const [slot, selectSlot] = createSignal(0);
    const complete = (i: number) => pieces()[i].rolls.length === parts[i].affixCount;
    const missing = () => parts.findIndex((_, i) => !complete(i));
    function missingText() {
      const i = missing();
      if (i < 0) return '';
      const count = parts[i].affixCount - pieces()[i].rolls.length;
      return partText(props.language, parts[i]) + ' · ' + t('missingRolls').replace('{n}', String(count));
    }
    return <Modal title={person(d) + ' · ' + t('presetParts') + ' / ' + t('tune')} close={close} closeLabel={t('close')}>
      <div class="wl-tuner">
        <div class="wl-modes wl-slots" role="group" aria-label={t('parts')}>
          <For each={parts}>{(part, i) =>
            <button aria-pressed={slot() === i()} data-incomplete={!complete(i())} onClick={() => selectSlot(i())}>
              {partText(props.language, part)}
              <small>{complete(i()) ? (part.hasSet ? setName(pieces()[i()].effectId) : t('solo')) :
                pieces()[i()].rolls.length + ' / ' + part.affixCount + ' ' + t('affix')}</small>
            </button>}
          </For>
        </div>
        <PieceEditor language={props.language} part={parts[slot()]} piece={pieces()[slot()]}
          change={piece => edit(list => list.map((item, i) => i === slot() ? piece : item))}/>
      </div>
      <footer>
        <Show when={missing() < 0} fallback={
          <button type="button" class="wl-fix-slot" onClick={() => selectSlot(missing())}>
            <span role="status">{missingText()}</span><ChevronRight size={14}/>
          </button>
        }>
          <span class="wl-count">{pieces().filter(isMax).length}/4 {t('full')}</span>
        </Show>
        <button onClick={close}>{t('cancel')}</button>
        <button class="wa-primary" disabled={missing() >= 0} onClick={() => {
          setDollSettings(all => ({...all, [mode]:{values:'tune', draft:pieces()}}));
          close();
        }}>{t('saveSetup')}</button>
      </footer>
    </Modal>;
  }
  function DollShortcut(p: { id: number; tier: number; weaponLevel: number }) {
    return <Show when={supported.get(p.id)} keyed>{d => {
      const weapon = models.find(m => m.id === preferred(d))!;
      const selectedWeapon = () => signatures.has(d.gunId) && p.tier > 0;
      const training = () => selectedWeapon() ? {level:p.weaponLevel, tier:p.tier} : maxWeapon;
      const pick = () => dollMode(d);
      const kit = createMemo(() => dollKit(d, weapon));
      const equipped = () => state().items.find(i => i.owner === d.gunId);
      const chooseValues = (values: 'maxValues' | 'baseValues') => {
        const mode = pick();
        setDollSettings(all => ({...all, [mode]:{...all[mode], values}}));
      };
      const changeMode = (m: Mode) => {
        if (pick() === m) return;
        // Carry the basic choice to new recommendations, without overwriting saved edits.
        const values = dollValues(d);
        if (!dollSettings()[m] && values !== 'tune') setDollSettings(all => ({...all, [m]:{values}}));
        setPreset(s => ({...s, [d.gunId]:m}));
      };
      return <section class="wl-doll">
        <div class="wl-caption"><Boxes size={16}/><b>{t('presetParts')}</b><Show when={simulate}><small>{t('offline')}</small></Show>
          <label class="lo-checkbox wl-include"><input type="checkbox" checked={includeFor(d.gunId)}
            aria-label={rewardText[props.language].issue + ' · ' + t('presetParts')}
            onChange={e => selectDollParts(e.currentTarget.checked ? d.gunId : undefined)}/>{rewardText[props.language].issue}</label>
        </div>
        <Show when={includeFor(d.gunId)} fallback={<p>{t('skipParts')}</p>}>
          <Modes value={pick()} change={changeMode}/>
          <DestinationChoices value={dollDestination()} change={targetDoll}/>
          <div class="wl-field wl-values">
            <span>{t('partValues')}</span>
            <div class="wl-modes" role="group" aria-label={t('partValues')}>
              <button aria-pressed={dollValues(d) === 'maxValues'} onClick={() => chooseValues('maxValues')}>{t('maxValues')}</button>
              <button aria-pressed={dollValues(d) === 'baseValues'} onClick={() => chooseValues('baseValues')}>{t('baseValues')}</button>
              <button class="wl-edit-kit" aria-haspopup="dialog" aria-pressed={dollValues(d) === 'tune'}
                onClick={() => show('tune')}><SlidersHorizontal size={13}/>{t('tune')}</button>
            </div>
          </div>
          <div class="wl-link">
            <div><b>{dollDestination() !== 'store' && name(weapon) + ' · '}{setName(activeSet(kit().pieces))}</b>
              <span>{dollDestination() !== 'store' && describe(training()) + ' · '}{t('parts')} × 4</span></div>
          </div>
          <ResultHint doll={d} model={weapon} to={dollDestination()}/>
          <Show when={dollDestination() !== 'store'}>
            <p>{label(d,weapon)} · {selectedWeapon() || !reusable(state(),weapon.id,d.gunId) ? t('new') : t('reuse')}</p>
          </Show>
          <Show when={kit().mode === 'official'}><p>{t('officialNote')}</p></Show>
        </Show>
        <div class="wl-buttons">
          <Show when={includeFor(d.gunId)}>
            <span class="wl-count" role="status">{dollValues(d) === 'baseValues' ? t('baseHint') :
              kit().pieces.filter(isMax).length + '/4 ' + t('full')}</span>
          </Show>
          <StockButton/>
        </div>
        <Show when={equipped()}>{item =>
          <p class="wl-done">{t('equipped')} · {name(item().model)} / {describe(item())} / {simulate ? setName(activeSet(item().pieces)) : t('parts') + ' × ' + item().attached}</p>}
        </Show>
      </section>;
    }}</Show>;
  }
  function Bar() {
    const storeOnly = () => destination() === 'store';
    const fill = () => {
      if (!storeOnly()) setTraining({level:String(maxWeapon.level),tier:maxWeapon.tier});
      w.maximize();
    };
    return <section class="wl-bar">
      <button class="wl-pick" onClick={() => show('pick')} aria-label={t('compatible') + ' · ' + name(model())}>
        <WeaponArt item={model()}/><span>
          <b>{name(model())}</b>
          <small>{label(w.doll(),model())} · {storeOnly() ? t('parts') + ' × 4' :
            (copy() ? t('reuse') : t('new'))}</small>
        </span><ChevronRight size={15}/>
      </button>
      <Show when={!storeOnly()}>
        <div class="wl-training">
          <div class="wl-stat">
            <span>{t('refine')}</span>
            <div class="lo-grades wl-tier" role="group" aria-label={t('refine')}>
              <For each={[1, 2, 3, 4, 5]}>{tier =>
                <button type="button" aria-pressed={settings().tier === tier}
                  classList={{'lo-lit':tier <= settings().tier}}
                  onClick={() => setTraining({tier})}>{rewardText[props.language].tier}{tier}<i/></button>
              }</For>
            </div>
          </div>
          <div class="wl-stat">
            <span>Lv.</span>
            <PresetNumber language={props.language} label={t('weaponLevel')} value={settings().level}
              max={maxWeapon.level} change={level => setTraining({level})}/>
          </div>
        </div>
      </Show>
      <button type="button" class="wl-fill" title={t('configOnly')} onClick={fill}>
        <ChevronsUp size={16}/>{t('finish')}
      </button>
      <div class="wl-actions">
        <DestinationChoices value={destination()} change={setDestination}/>
        <div class="wl-field wl-source">
          <span>{t('partValues')}</span>
          <div class="wl-modes" role="group" aria-label={t('partValues')}>
            <button type="button" aria-pressed={!w.useDraft()} onClick={() => w.setUseDraft(false)}>{t('asPlan')}</button>
            <button type="button" aria-pressed={w.useDraft()} onClick={() => w.setUseDraft(true)}>{t('draftChoice')}</button>
          </div>
        </div>
        <ResultHint doll={w.doll()} model={model()} to={destination()}/>
      </div>
      <Show when={invalid()}><p class="wl-invalid" role="alert">{t(missingDoll() ? 'missingDoll' : 'levelHint')}</p></Show>
    </section>;
  }
  function Picker() {
    const [filter, change] = createSignal('');
    const results = createMemo(() => allowed().filter(m =>
      matches(byId().get(m.id) ?? {id:m.id,name:''}, normalize(filter())) ||
      linked(m).some(d => normalize(person(d)).includes(normalize(filter())))));
    return <Modal wide title={person(w.doll()) + ' / ' + t('compatible')} close={close} closeLabel={t('close')}>
      <label class="wa-search"><Search size={16}/><input autofocus type="search" aria-label={t('compatible')}
        placeholder={t('weapons') + ' / ' + t('reference') + ' / ID'} onInput={e => change(e.currentTarget.value)}/></label>
      <p class="wl-help">{t('copyNote')}</p>
      <div class="wl-picker">
        <For each={results()} fallback={<p>{t('noMatch')}</p>}>{m => {
          const owned = () => reusable(state(), m.id, w.doll().gunId);
          return <button aria-pressed={m.id === model().id} onClick={() => {
            setSelection(s => ({...s, [w.doll().gunId]:m.id}));
            close();
          }}>
            <WeaponArt item={m}/>
            <span><b>{name(m)}</b><code>★{m.rank} · #{m.id} · {owned() ? t('reuse') : t('new')}</code>
              <small>{m.id === preferred(w.doll()) ? label(w.doll(),m) : linked(m).map(person).join(' / ') || t('universal')}</small></span>
            <Show when={m.id === model().id}><Check size={15}/></Show>
          </button>;
        }}</For>
      </div>
    </Modal>;
  }
  function Inspect(p: { plan: boolean }) {
    const [filter, change] = createSignal('');
    const [focusShared, limit] = createSignal(false);
    const [page, jump] = createSignal(0);
    const [expanded, expand] = createSignal(-1);
    const loose = () => !p.plan && viewLoose();
    const all = createMemo<Kit[]>(() => {
      if (p.plan) {
        const settings = batchSettings()!;
        return prepareBatch(batchState(settings.addDolls), plansFor(settings), settings).items;
      }
      if (loose()) return [...state().loose].reverse();
      const recent = new Set(current().recent);
      return [...state().items].reverse().sort((a,b) => Number(recent.has(b.serial)) - Number(recent.has(a.serial)));
    });
    const instance = (kit: Kit) => !loose() ? kit as Instance : undefined;
    const heldIds = createMemo(() => new Set(state().items.map(i => i.serial)));
    const origin = (item: Instance) => {
      if (!p.plan) return 'No.' + item.serial;
      if (item.serial < 0) return t('starterWeapons');
      return t(heldIds().has(item.serial) ? 'heldWeapons' : 'newWeapons');
    };
    const sharedCount = () => all().filter(k => linked(k.model).length > 1).length;
    const owner = (kit: Kit) => supported.get(instance(kit)?.owner ?? 0);
    const results = createMemo(() => {
      const term = normalize(filter());
      return all().filter(k => (!focusShared() || linked(k.model).length > 1) &&
        (!term || normalize([name(k.model), k.model.id, k.model.type,
          ...linked(k.model).map(person), k.reference && person(k.reference), owner(k) && person(owner(k)!),
          setName(activeSet(k.pieces)), instance(k)?.serial].join(' ')).includes(term)));
    });
    const count = () => Math.max(1, Math.ceil(results().length / 8));
    let scroll!: HTMLDivElement;
    function reset(next = 0) {
      expand(-1);
      jump(next);
      if (scroll) scroll.scrollTop = 0;
    }
    function tab(showLoose: boolean) {
      setLoose(showLoose);
      change('');
      reset();
    }
    return <Modal wide title={t(p.plan ? 'checkPlan' : 'inventory') + (simulate ? ' · ' + t('offline') : '')} close={close} closeLabel={t('close')}>
      <div class="wl-view">
        <Show when={p.plan} fallback={<>
          <Show when={current().note}><div class="wl-confirm" role="status"><Check size={16}/>{current().note}</div></Show>
          <div class="wa-types">
            <button aria-pressed={!loose()} onClick={() => tab(false)}>{t('weapons')} · {state().items.length}</button>
            <button aria-pressed={loose()} onClick={() => tab(true)}>{t('loose') + ' ' + t('parts')} · {state().loose.length * 4}</button>
            <button class="wl-undo" disabled={!session.canUndo()} onClick={() => {
              const restored = session.undo();
              if (restored) syncAccount(restored);
              tab(!state().items.length && !!state().loose.length);
            }}><Undo2 size={14}/>{t('inventoryUndo')}</button>
          </div>
        </>}>
          <div class="wl-plan-top"><Modes value={mode()} change={setMode}/>
            <button aria-pressed={focusShared()} onClick={() => {limit(!focusShared());reset();}}>
              {t('shared')} · {sharedCount()}
            </button>
          </div>
          <p class="wl-help">{t('perCopy')}<br/>
            {mode() === 'official' && t('officialNote')}</p>
        </Show>
        <label class="wa-search"><Search size={15}/><input type="search" aria-label={t('searchGear')}
          placeholder={t('searchGear')} value={filter()} onInput={e => { change(e.currentTarget.value); reset(); }}/></label>
        <div class="wl-list" ref={scroll}>
          <For each={results().slice(page()*8,page()*8+8)} fallback={<p class="wl-help">{t('noMatch')}</p>}>{(kit,i) => {
            const num = instance(kit);
            const refs = linked(kit.model);
            const parts = weaponTypes.find(type => type.weapon === kit.model.type)!.parts;
            const isOpen = () => expanded() === i();
            return <div class="wl-row">
              <div>
                <button aria-expanded={isOpen()} onClick={() => expand(isOpen() ? -1 : i())}>
                  <WeaponArt item={kit.model}/>
                  <span><b>{name(kit.model)}</b><small>#{kit.model.id} · {num ? describe(num) : t('loose')}</small></span>
                </button>
                <div>
                  <Show when={p.plan && refs.length > 1} fallback={
                    <span>{num && !p.plan ? (owner(kit) ? t('equipped') + ' · ' + person(owner(kit)!) : t('free')) :
                      kit.reference ? person(kit.reference) : t('universal')}</span>}>
                    <div class="wl-modes wl-refs" role="group" aria-label={name(kit.model) + ' · ' + t('reference')}>
                      <For each={refs}>{d => <button data-doll={d.gunId} aria-pressed={kit.reference?.gunId === d.gunId}
                        onClick={() => setChoices(s => ({...s,[kit.model.id]:d.gunId}))}>{person(d)}</button>}</For>
                    </div>
                  </Show>
                  <small>{num ? origin(num) + ' · ' : ''}{t(kit.mode === 'draft' ? 'asDraft' : kit.mode)}</small>
                </div>
                <button aria-expanded={isOpen()} onClick={() => expand(isOpen() ? -1 : i())}>
                  <span><b>{kit.pieces.length ? setName(activeSet(kit.pieces)) : t('noParts')}</b><small>{kit.pieces.filter(isMax).length}/4 {t('full')}</small></span>
                  <ChevronDown size={14}/>
                </button>
              </div>
              <Show when={isOpen()}>
                <div class="wl-breakdown">
                  <b>{t('reference')} · {kit.reference ? person(kit.reference) : t('universal')}</b>
                  <For each={kit.pieces}>{(piece,index) =>
                    <div><span>{partText(props.language,parts[index()])} · {piece.effectId ? setName(piece.effectId) : t('solo')}</span>
                      <span>{piece.rolls.map(r => statText(props.language,r.propertyId) + ' +' + format(r.propertyId,value(r))).join(' / ')}</span>
                    </div>}
                  </For>
                  <strong>{totals(kit.pieces).map(a => statText(props.language,a.id) + ' +' + format(a.id,a.value)).join(' · ')}</strong>
                </div>
              </Show>
            </div>;
          }}</For>
        </div>
        <div class="wl-pages">
          <span>{results().length} · {t(simulate ? 'draft' : 'localDraft')}</span>
          <button disabled={!page()} onClick={() => reset(page()-1)}>‹</button>
          <code>{page()+1} / {count()}</code>
          <button disabled={page() >= count()-1} onClick={() => reset(page()+1)}>›</button>
        </div>
        <Show when={p.plan}><footer>
          <button onClick={close}>{t('back')}</button>

        </footer></Show>
      </div>
    </Modal>;
  }

  function Dialogs() {
    return <>
      <Show when={dialog() === 'tune' && supported.get(dollParts() ?? 0)} keyed>{d => <DollTuner doll={d}/>}</Show>
      <Show when={dialog() === 'pick'}><Picker/></Show>
      <Show when={dialog() === 'plan'}><Inspect plan/></Show>
      <Show when={dialog() === 'inventory'}><Inspect plan={false}/></Show>
    </>;
  }
  return { Quick, DollShortcut, Bar, StockButton, Dialogs, selectAccount, reviewBatch, reviewDoll, reviewEditor,
    includeFor, clearDoll, pendingCount, starterCount, held:()=>state().items.length, invalid, sync, snapshot, valid:session.valid, confirm };
}
