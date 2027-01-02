import { For, Show, batch, createMemo, createSignal, onCleanup, onMount, type JSX } from 'solid-js';
import { Dynamic } from 'solid-js/web';
import {
  ArrowLeftRight, BadgeCheck, BookOpen, Boxes, Calculator, Check, ChevronsUp,
  Crosshair, Crown, Dices, Droplets, Flame, Layers, Orbit, RotateCcw, Search,
  Shield, ShieldCheck, ShieldPlus, SlidersHorizontal, Snowflake, Sword, Swords,
  Target, Undo2, Users, Waves, Waypoints, X, Zap,
} from 'lucide-solid';
import type { Language } from '../i18n';
import { catalogName, type CatalogEntry } from './localCatalog';
import { matches, normalize } from './localOpsModel';
import { MOD_POWER_NAMES } from './attachmentNames';
import { effectDescription, recommendationNote, selectionNote, universalNote } from './attachmentDescriptions';
import { attachmentText, statText, partText, type Label } from './attachmentText';
import {
  activeSet, affixes, applyPreset, attribute, clientTableVersion, dolls, effect,
  format, isMax, maxRoll, pool, recommendation, sample, setEffects, totals,
  universal, value, weapon, weaponTypes, type Doll, type Draft, type Mode, type Piece,
  type Part, type Roll,
} from './attachmentModel';
import '../styles/attachments.css';

const modes = [
  { key: 'universal', icon: Crown },
  { key: 'official', icon: BadgeCheck },
  { key: 'community', icon: Users },
] as const;
const emblems: Record<number, [typeof Target, string]> = {
  1: [Target, '#eeb380'], 2: [Swords, '#9ac7e9'], 3: [Orbit, '#f7b274'],
  4: [Waypoints, '#c7a5fa'], 5: [ShieldPlus, '#73d5ad'], 6: [ShieldCheck, '#8fb3f6'],
  7: [Crosshair, '#ccccd8'], 8: [Flame, '#ff8770'], 9: [Snowflake, '#92d4ff'],
  10: [Droplets, '#b4d581'], 11: [Zap, '#e2b1fe'], 12: [Waves, '#72cedd'],
  13: [Calculator, '#ffcd71'], 14: [Shield, '#83dec7'], 15: [Sword, '#ffa580'],
  16: [Boxes, '#d3aeff'],
};

export function createAttachmentWorkspace() {
  const [doll, choose] = createSignal(dolls.find(d => d.gunId === 1027) ?? dolls[0]);
  const [mode, changeMode] = createSignal<Mode>('universal');
  const [useDraft, setUseDraft] = createSignal(false);
  const [override, overrideSet] = createSignal<number>();
  const target = () => override() ?? recommendation(doll(), mode()).effectId;
  // Keep drafts when changing dolls or visiting adjacent sections. No account or disk access.
  const histories = new Map<number, Draft[]>();
  const [history, setHistory] = createSignal([sample(doll(), mode())]);
  const draft = () => history()[history().length - 1];

  function selectDoll(next: Doll) {
    if (next === doll()) return;
    histories.set(doll().gunId, history());
    batch(() => {
      choose(next);
      setUseDraft(false);
      overrideSet(undefined);
      setHistory(histories.get(next.gunId) ?? [sample(next, mode())]);
    });
  }
  function selectMode(next: Mode) {
    batch(() => {
      changeMode(next);
      setUseDraft(false);
      overrideSet(undefined);
    });
  }
  function commit(next: Draft) {
    if (JSON.stringify(next) !== JSON.stringify(draft())) setHistory(h => [...h.slice(-29), next]);
  }
  return {
    doll, mode, target, draft, selectDoll, selectMode, commit, useDraft, setUseDraft,
    custom: () => target() !== recommendation(doll(), mode()).effectId,
    selectSet(id: number) {
      overrideSet(id);
      setUseDraft(false);
    },
    maximize(i?: number) {
      commit(applyPreset(draft(), doll(), mode(), target(), i));
      setUseDraft(i !== undefined);
    },
    reset() {
      setUseDraft(false);
      overrideSet(undefined);
      commit(sample(doll(), mode()));
    },
    canUndo: () => history().length > 1,
    undo() {
      setHistory(h => h.length > 1 ? h.slice(0, -1) : h);
      setUseDraft(true);
    },
  };
}

type PanelProps = {
  offlinePreview?: boolean;
  loadout?: JSX.Element;
  stock?: JSX.Element;
  submit?: JSX.Element;
  language: Language;
  workspace: ReturnType<typeof createAttachmentWorkspace>;
  entry: (id: number) => CatalogEntry | undefined;
  art: (entry: CatalogEntry | undefined) => JSX.Element;
};

export function Modal(p: { title: string; close: () => void; closeLabel: string; children: JSX.Element; wide?: boolean }) {
  let dialog!: HTMLDialogElement;
  onMount(() => dialog.showModal());
  onCleanup(() => dialog.close());
  return (
    <dialog class="wa-modal" classList={{ 'wa-wide': p.wide }} ref={dialog}
      aria-label={p.title} onCancel={p.close} onClick={e => {
        if (e.target === dialog) p.close();
      }}>
      <div>
        <header><h2>{p.title}</h2><button aria-label={p.closeLabel} onClick={p.close}><X size={18} /></button></header>
        {p.children}
      </div>
    </dialog>
  );
}

export function PieceEditor(p: { language: Language; part: Part; piece: Piece; change: (piece: Piece) => void }) {
  const t = (key: Label) => attachmentText(p.language, key);
  const stat = (id: number) => statText(p.language, id);
  const setName = (id: number) => MOD_POWER_NAMES[p.language][effect(id).powerIdForPlan201];
  const piece = () => p.piece;
  const edit = (next: Piece) => p.change(next);
  const rolls = () => piece().rolls;
  const update = (fn: (r: Roll) => Roll) => edit({ ...piece(), rolls: rolls().map(fn) });
  const change = (id: number, patch: Partial<Pick<Roll, 'base' | 'calibration'>>) =>
    update(r => r.propertyId === id ? { ...r, ...patch } : r);
  const selected = (id: number) => rolls().some(r => r.propertyId === id);
  const complete = () => rolls().length === p.part.affixCount;
  function toggle(id: number) {
    if (selected(id)) edit({ ...piece(), rolls: rolls().filter(r => r.propertyId !== id) });
    else if (!complete()) edit({ ...piece(), rolls: [...rolls(), maxRoll(id)] });
  }
  function randomize() {
    update(r => {
      const tiers = attribute(r.propertyId).standardBaseRolls;
      return { ...r, base: tiers[Math.floor(Math.random() * tiers.length)] };
    });
  }
  return (
    <div class="wa-editor">
      <Show when={p.part.hasSet}>
        <div class="wa-set-picker">
          <b>{t('sets')}</b>
          <div class="wa-set-options" role="group" aria-label={t('sets')}>
            <For each={setEffects}>{s =>
              <button type="button" data-effect={s.effectId} aria-pressed={piece().effectId === s.effectId}
                title={effectDescription(p.language, s)} onClick={() => edit({...piece(), effectId:s.effectId})}>
                {setName(s.effectId)}
              </button>}
            </For>
          </div>
        </div>
      </Show>
      <div class="wa-choice-label">
        <b>{t('affix')} · {rolls().length} / {p.part.affixCount}</b>
        <span>{complete() ? t('change') : t('affix') + ' +' + (p.part.affixCount - rolls().length)}</span>
      </div>
      <div class="wa-choices">
        <For each={pool(p.part)}>{a =>
          <button aria-pressed={selected(a.propertyId)} disabled={complete() && !selected(a.propertyId)}
            onClick={() => toggle(a.propertyId)}>
            <Show when={selected(a.propertyId)}><Check size={13}/></Show>{stat(a.propertyId)}
          </button>}
        </For>
      </div>
      <div class="wa-rolls">
        <div><b>{t('affix')}</b><b>{t('initial')}</b><b>{t('calibrate')}</b><b>{t('result')}</b></div>
        <For each={rolls().map(r => r.propertyId)}>{id => {
          const r = () => rolls().find(a => a.propertyId === id)!;
          return <div>
            <span>{stat(id)}</span>
            <div class="wa-base-options" role="group" aria-label={stat(id) + ' · ' + t('initial')}>
              <For each={attribute(id).standardBaseRolls}>{n =>
                <button type="button" data-base={n} aria-pressed={r().base === n}
                  onClick={() => change(id, {base:n})}>{format(id, n)}</button>}
              </For>
            </div>
            <label>
              <input aria-label={stat(id) + ' · ' + t('calibrate')} type="range" min="0"
                max={attribute(id).maxCalibrationPermille} step="100" value={r().calibration}
                onInput={e => change(id, { calibration: Number(e.currentTarget.value) })} />
              <code>+{r().calibration / 10}%</code>
            </label>
            <strong>+{format(id, value(r()))}</strong>
          </div>;
        }}</For>
      </div>
      <div class="wa-tools">
        <button disabled={!rolls().length} onClick={randomize}><Dices size={15}/>{t('random')}</button>
        <button disabled={!rolls().length} onClick={() => update(r => maxRoll(r.propertyId))}>
          <ChevronsUp size={16}/>{t('maximize')}
        </button>
      </div>
    </div>
  );
}

export default function AttachmentPanel(props: PanelProps) {
  const w = props.workspace;
  const t = (key: Label) => attachmentText(props.language, key);
  const stat = (id: number) => statText(props.language, id);
  const title = (part: Part) => partText(props.language, part);
  const setName = (id: number) => MOD_POWER_NAMES[props.language][effect(id).powerIdForPlan201];
  const description = (id: number) => effectDescription(props.language, effect(id));
  const name = (d: Doll) => {
    const entry = props.entry(d.gunId);
    return entry ? catalogName(entry, props.language) : d.name;
  };
  const typeName = (d: Doll) => props.language === 'zh' ? d.weapon : weapon(d).code;
  const parts = () => weapon(w.doll()).parts;
  const active = createMemo(() => activeSet(w.draft()));
  const summary = createMemo(() => totals(w.draft()));
  const fullCount = () => w.draft().filter(isMax).length;
  const [filter, setFilter] = createSignal('');
  const [modal, setModal] = createSignal<'dolls' | 'details' | number>();
  const [feedback, setFeedback] = createSignal('');
  let timeout: ReturnType<typeof setTimeout>;
  let list!: HTMLDivElement;
  function flash(text: string) {
    clearTimeout(timeout);
    setFeedback(text);
    timeout = setTimeout(() => setFeedback(''), 2300);
  }
  onCleanup(() => clearTimeout(timeout));
  const close = () => setModal(undefined);
  const sets = createMemo(() => setEffects.filter(s =>
    normalize([s.name, setName(s.effectId), s.description, description(s.effectId)].join(' ')).includes(normalize(filter()))));
  function revealTarget() {
    setFilter('');
    queueMicrotask(() => {
      const row = list.querySelector<HTMLButtonElement>('[aria-pressed=true]');
      if (row) list.scrollTop = row.offsetTop - (list.clientHeight - row.offsetHeight) / 2;
    });
  }
  function chooseMode(mode: Mode) {
    w.selectMode(mode);
    setFeedback('');
    revealTarget();
  }
  function maximize(i?: number) {
    w.maximize(i);
    flash((i === undefined ? t('maxAll') : title(parts()[i])) + ' · ' + t('saved'));
  }
  const context = () => w.mode() === 'official' ? t('officialNote')
    : w.mode() === 'community' ? recommendationNote(props.language, w.doll()) : universalNote(props.language, universal);
  const hint = () => w.custom() ? t('customNote') : context();
  const rollNames = (part: Part) => affixes(w.doll(), w.mode(), part).map(stat).join(' / ');

  function DollPicker() {
    const [query, setQuery] = createSignal('');
    const [type, setType] = createSignal(0);
    const results = createMemo(() => dolls.filter(d => {
      const entry = props.entry(d.gunId) ?? { id: d.gunId, name: d.name };
      return (!type() || d.weaponTypeId === type()) && matches(entry, normalize(query()));
    }));
    return (
      <Modal wide title={t('switch') + ' · ' + dolls.length} close={close} closeLabel={t('close')}>
        <label class="wa-search"><Search size={16} /><input type="search" autofocus
          aria-label={t('find')} placeholder={t('find')} onInput={e => setQuery(e.currentTarget.value)} /></label>
        <div class="wa-types">
          <button aria-pressed={!type()} onClick={() => setType(0)}>{t('all')}</button>
          <For each={weaponTypes}>{a =>
            <button aria-pressed={type() === a.weaponTypeId} onClick={() => setType(a.weaponTypeId)}>
              {props.language === 'zh' ? a.weapon : a.code}
            </button>}
          </For>
        </div>
        <div class="wa-roster">
          <For each={results()} fallback={<p>{t('noMatch')}</p>}>{d =>
            <button aria-pressed={d === w.doll()} onClick={() => {
              w.selectDoll(d);
              setFeedback('');
              close();
              revealTarget();
            }}>
              <span class="lo-art lo-portrait">{props.art(props.entry(d.gunId))}</span>
              <b>{name(d)}</b><code>{weapon(d).code} · {d.gunId}</code>
            </button>}
          </For>
        </div>
      </Modal>
    );
  }

  function Details() {
    const sources = () => w.mode() === 'universal' ? universal.sources : w.doll().community.sources;
    return (
      <Modal title={name(w.doll()) + ' / ' + t(w.mode())} close={close} closeLabel={t('close')}>
        <div class="wa-info">
          <h3>{t(w.mode())} · {setName(recommendation(w.doll(), w.mode()).effectId)}</h3>
          <p>{context()}</p>
          <Show when={w.mode() === 'official'}><p>{recommendationNote(props.language, w.doll())}</p></Show>
          <h3>{t('target')} · {setName(w.target())}{w.custom() && ' (' + t('custom') + ')'}</h3>
          <p>{description(w.target())}</p>
          <For each={parts()}>{part => <div><b>{title(part)}</b><span>{rollNames(part)}</span></div>}</For>
          <p>{t('applyInfo')}</p>
          <h3>{t('references')}</h3>
          <Show when={w.mode() === 'official'}><p>GunSuitTipsData #{w.doll().official.tipId} · v{clientTableVersion}</p></Show>
          <Show when={w.mode() !== 'universal'}><p>{selectionNote(props.language, w.doll())}</p></Show>
          <For each={sources()}>{s => <p>{s.publisher} · {s.label} {s.date}<code>{s.url}</code></p>}</For>
        </div>
      </Modal>
    );
  }

  function Tune(p: { index: number }) {
    const part = parts()[p.index];
    const [piece, edit] = createSignal<Piece>(w.draft()[p.index]);
    const complete = () => piece().rolls.length === part.affixCount;
    return (
      <Modal title={title(part) + ' / ' + t('tune')} close={close} closeLabel={t('close')}>
        <PieceEditor language={props.language} part={part} piece={piece()} change={edit}/>
        <footer>
          <button onClick={close}>{t('cancel')}</button>
          <button class="wa-primary" disabled={!complete()} onClick={() => {
            w.commit(w.draft().map((item, i) => i === p.index ? piece() : item));
            w.setUseDraft(true);
            close();
            flash(title(part) + ' · ' + t('saved'));
          }}>{t(props.offlinePreview ? 'done' : 'saveDraft')}</button>
        </footer>
      </Modal>
    );
  }

  return (
    <>
      <aside class="wa-sets">
        <div><h2><Layers size={16}/>{t('sets')}<code>{sets().length}</code></h2>
          <label class="wa-search"><Search size={15} />
            <input type="search" aria-label={t('findSet')} placeholder={t('findSet')} value={filter()}
              onInput={e => setFilter(e.currentTarget.value)} />
          </label>
        </div>
        <div class="wa-list" ref={list}>
          <For each={sets()} fallback={<p>{t('noMatch')}</p>}>{s =>
            <button aria-pressed={w.target() === s.effectId} title={description(s.effectId)}
              onClick={() => { w.selectSet(s.effectId); setFeedback(''); }}>
              <i style={{ '--set-color': emblems[s.effectId][1] }}><Dynamic component={emblems[s.effectId][0]} size={18}/></i>
              <span>{setName(s.effectId)}</span>
              <Show when={w.target() === s.effectId}><Check size={15}/></Show>
            </button>}
          </For>
        </div>
        {props.stock}
        <small><ShieldCheck size={14}/>{t(props.offlinePreview ? 'offline' : 'localDraft')}</small>
      </aside>
      <section class="wa-main">
        <div class="wa-head">
          <button class="wa-hero" onClick={() => setModal('dolls')} aria-label={t('switch') + ' · ' + name(w.doll())}>
            <span class="lo-art lo-portrait">{props.art(props.entry(w.doll().gunId))}</span>
            <span><small>{typeName(w.doll())} · {w.doll().gunId}</small>
              <b>{name(w.doll())}</b>
              <span>{t('switch')}<ArrowLeftRight size={13}/></span>
            </span>
          </button>
          <div class="wa-rec">
            <div class="wa-modes">
              <For each={modes}>{m =>
                <button aria-pressed={w.mode() === m.key} onClick={() => chooseMode(m.key)}>
                  <m.icon size={17}/>
                  <span>{t(m.key)}<b>{setName(recommendation(w.doll(), m.key).effectId)}</b></span>
                </button>}
              </For>
            </div>
            <div class="wa-context"><span title={hint()}>{hint()}</span>
              <button onClick={() => setModal('details')}><BookOpen size={14}/>{t('source')}</button>
            </div>
          </div>
        </div>
        {props.loadout}
        <div class="wa-apply">
          <div>
            <div><small>{t('target')}</small><strong>{setName(w.target())}</strong>
              <span>{w.custom() ? t('custom') + ' · ' : ''}{t(w.mode() === 'universal' ? 'generalStats' : 'communityStats')}</span>
            </div>
            <p>{description(w.target())}</p>
          </div>
          <button class="wa-primary" onClick={() => maximize()} title={t('applyInfo')}>
            <ChevronsUp size={19}/>{t('maxAll')}
          </button>
        </div>
        <div class="wa-grid">
          <For each={parts()}>{(part, i) => {
            const piece = () => w.draft()[i()];
            const full = () => isMax(piece());
            return (
              <article class="wa-part" data-index={i()} data-full={full()}>
                <header>
                  <code>0{part.position}</code>
                  <div><h3>{title(part)}</h3>
                    <span>{part.hasSet ? setName(piece().effectId!) : t('solo')} · {part.affixCount} {t('affix')}</span>
                  </div>
                  <button onClick={() => setModal(i())}><SlidersHorizontal size={14}/>{t('tune')}</button>
                  <button class="wa-up" title={rollNames(part) + ' · ' + t('applyInfo')} onClick={() => maximize(i())}>
                    <ChevronsUp size={15}/>{t('max')}
                  </button>
                </header>
                <div class="wa-stats">
                  <For each={piece().rolls}>{r => {
                    const final = value(r);
                    const max = attribute(r.propertyId).maxFinal;
                    return <div title={t('initial') + ' ' + format(r.propertyId, r.base) + ' · ' + t('calibrate') + ' +' + r.calibration / 10 + '%'}>
                      <span>{stat(r.propertyId)}</span>
                      <i><i style={{ width: final / max * 100 + '%' }}/></i>
                      <strong>+{format(r.propertyId, final)}</strong>
                    </div>;
                  }}</For>
                </div>
              </article>
            );
          }}</For>
        </div>
        <div class="wa-bottom">
          <div class="wa-totals">
            <b>{t('current')}</b>
            <For each={summary()}>{a => <span>{stat(a.id)} <strong>+{format(a.id, a.value)}</strong></span>}</For>
          </div>
          <div class="wa-status">
            <b data-active={!!active()} title={active() ? description(active()!) : t('bonus')}>
              <Layers size={14}/>{active() ? setName(active()!) + ' · ' + t('active') : t('mixed')}
            </b>
            <span>{fullCount()}/4 {t('full')}</span>
            <span role="status">{feedback() || (!w.canUndo() ? t('demo') + ' · ' : '') + t(props.offlinePreview ? 'draft' : 'localDraft')}</span>
            <button disabled={!w.canUndo()} onClick={() => { w.undo(); flash(t('undo')); }}><Undo2 size={14}/>{t('undo')}</button>
            <button onClick={() => { w.reset(); revealTarget(); flash(t('demo')); }}><RotateCcw size={13}/>{t('reset')}</button>
            {props.submit}
          </div>
        </div>
      </section>
      <Show when={modal() === 'dolls'}><DollPicker /></Show>
      <Show when={modal() === 'details'}><Details /></Show>
      <Show when={typeof modal() === 'number'}><Tune index={modal() as number} /></Show>
    </>
  );
}
