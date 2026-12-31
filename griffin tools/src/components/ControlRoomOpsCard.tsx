import { For, Show, createSignal } from 'solid-js';
import { Building2, Check, Clock, LoaderCircle, RefreshCw, Sparkles, Zap } from 'lucide-solid';
import type { Language } from '../i18n';

type ActiveDispatch = {
  placeId: number;
  placeName: string;
  guns: number[];
  tags: number[];
  startReal: number;
  durationSec: number;
  remainingSec: number;
  ready: boolean;
};

type ControlRoomStatus = {
  uid: number;
  online: boolean;
  level: number;
  maxLevel: number;
  syncExp: number;
  nextLevelExp: number;
  nextLevelCost: number;
  buildingMaterials: number;
  weeklyCompleted: number;
  weekKey: string;
  claimedMilestones: number;
  staminaUnits: number;
  staminaCap: number;
  gainItem: number;
  gainUnits: number;
  gainCap: number;
  examineTasksClaimed: number;
  examineTasksTotal: number;
  examineFinalsClaimed: number;
  examineFinalsTotal: number;
  dispatches: ActiveDispatch[];
};

const copy = {
  zh: {
    title: '调度室管理',
    subtitle: '一键完成当前 20 小时调度派遣、完成全部人形调度考核、查看同调数据门槛或调整调度室等级与产出',
    uidLabel: '账号 UID',
    loadBtn: '加载状态',
    statLevel: '调度室等级',
    statSyncExp: '同调数据（好感）',
    statMat: '复合建材 (191001)',
    statWeekly: '本周派遣次数',
    statExamine: '调度考核进度',
    statProd: '储存体力 / 产出',
    maxed: '已满级',
    needCost: '下级需 {n}',
    syncExpShort: '提示：当前同调数据 {cur} < 下一级所需 {req}，请在账号页提升人形好感度（契合度）以解锁升级。',
    activeDispatchesTitle: '进行中的调度派遣（{count}）',
    noDispatches: '当前没有正在执行的派遣任务。',
    readyBadge: '可结算',
    dollsLabel: '人形',
    finishDispatchesBtn: '一键完成当前调度派遣',
    completeExamineBtn: '一键完成全部调度考核',
    fillProdBtn: '一键拉满储存体力与产出',
    levelLabel: '调度室等级 (1–{max})',
    weeklyLabel: '本周派遣次数 (0–999)',
    resetClaimsLabel: '重置本周次数奖励领取状态',
    saveBtn: '保存调度室设置',
    reenterHint: '若账号当前已打开调度室界面，退回大厅后重新进入调度室即可立即结算或看到最新状态。',
    uidInvalid: '请先输入有效的账号 UID。',
    loadedNotice: '已加载 UID {uid} 的调度室状态（Lv.{lv}，进行中派遣 {cnt} 队）。',
    finishedNotice: '已将 {finished}/{total} 队派遣设为立即可结算，请在游戏内前往调度室领取。',
    finishedNoneNotice: '当前没有需要加速的进行中派遣任务（共 {total} 队）。',
    examineConfirm: '确认将账号 {uid} 的全部人形调度考核设为已完成，并补发未领取的奖励？',
    examineDoneNotice: '调度考核已全部完成（新增 {tasks} 项任务、{finals} 个最终奖励，总计 {totalDolls} 位人形）。',
    fillDoneNotice: '已将调度室储存体力与当前生产物资补满至上限。',
    savedNotice: '调度室设置已保存（Lv.{lv}，本周派遣 {weekly} 次）。',
  },
  en: {
    title: 'Control Room',
    subtitle: 'Instantly finish 20h active dispatches, complete all doll assessments, inspect sync EXP gate, or adjust level & production',
    uidLabel: 'Account UID',
    loadBtn: 'Load status',
    statLevel: 'Room Level',
    statSyncExp: 'Sync Data (Bond)',
    statMat: 'Building Mat (191001)',
    statWeekly: 'Weekly Dispatches',
    statExamine: 'Assessments',
    statProd: 'Stamina / Gain',
    maxed: 'MAX',
    needCost: 'Next: {n}',
    syncExpShort: 'Note: Sync Data {cur} < required {req} for next level. Raise doll bond levels on the Accounts tab to unlock upgrading.',
    activeDispatchesTitle: 'Active Dispatches ({count})',
    noDispatches: 'No active dispatches right now.',
    readyBadge: 'Ready',
    dollsLabel: 'Dolls',
    finishDispatchesBtn: 'Finish active dispatches now',
    completeExamineBtn: 'Complete all doll assessments',
    fillProdBtn: 'Fill stored stamina & production',
    levelLabel: 'Control Room Level (1–{max})',
    weeklyLabel: 'Weekly Completed Count (0–999)',
    resetClaimsLabel: 'Reset weekly milestone claim flags',
    saveBtn: 'Save Control Room',
    reenterHint: 'If the Control Room screen is already open in-game, exit and re-enter it to settle immediately.',
    uidInvalid: 'Enter a valid account UID first.',
    loadedNotice: 'Loaded Control Room for UID {uid} (Lv.{lv}, {cnt} active dispatches).',
    finishedNotice: 'Fast-forwarded {finished}/{total} active dispatches to ready state. Settle them in-game.',
    finishedNoneNotice: 'No running dispatches needed fast-forwarding ({total} total).',
    examineConfirm: 'Complete and claim ALL doll assessments (granting unclaimed rewards) for account {uid}?',
    examineDoneNotice: 'Completed all assessments (+{tasks} tasks, +{finals} final rewards across {totalDolls} dolls).',
    fillDoneNotice: 'Filled Control Room stored stamina and active material production to cap.',
    savedNotice: 'Saved Control Room settings (Lv.{lv}, weekly dispatches: {weekly}).',
  },
  es: {
    title: 'Sala de despacho',
    subtitle: 'Completa las expediciones de 20 horas y las evaluaciones de los personajes, consulta los requisitos de sincronización o ajusta el nivel y la producción de la sala.',
    uidLabel: 'UID de la cuenta',
    loadBtn: 'Cargar estado',
    statLevel: 'Nivel de la sala de despacho',
    statSyncExp: 'Datos de sincronización',
    statMat: 'Materiales compuestos (191001)',
    statWeekly: 'Expediciones de esta semana',
    statExamine: 'Evaluación de despacho',
    statProd: 'Resistencia y producción',
    maxed: 'MÁX',
    needCost: 'Siguiente nivel · {n}',
    syncExpShort: 'Tienes {cur} de los {req} datos de sincronización necesarios. Aumenta la afinidad de tus personajes en Cuentas para desbloquear la mejora.',
    activeDispatchesTitle: 'Expediciones activas ({count})',
    noDispatches: 'No hay expediciones activas.',
    readyBadge: 'Listo',
    dollsLabel: 'Personajes',
    finishDispatchesBtn: 'Completar expediciones activas',
    completeExamineBtn: 'Completar todas las evaluaciones',
    fillProdBtn: 'Maximizar la resistencia y la producción',
    levelLabel: 'Nivel de la sala (1–{max})',
    weeklyLabel: 'Expediciones semanales (0–999)',
    resetClaimsLabel: 'Reiniciar recompensas semanales cobradas',
    saveBtn: 'Guardar ajustes de la sala',
    reenterHint: 'Si ya tienes abierta la sala de despacho, vuelve al menú principal y entra de nuevo para recoger las recompensas o ver los cambios.',
    uidInvalid: 'Escribe un UID válido primero.',
    loadedNotice: 'Se cargó la sala de despacho de la cuenta {uid} (nivel {lv}, {cnt} expediciones activas).',
    finishedNotice: 'Expediciones listas para recoger en la sala de despacho del juego · {finished}/{total}.',
    finishedNoneNotice: 'No había expediciones que acelerar ({total} en total).',
    examineConfirm: '¿Completar las evaluaciones de todos los personajes de la cuenta {uid} y entregar las recompensas pendientes?',
    examineDoneNotice: 'Evaluaciones completadas (+{tasks} tareas, +{finals} recompensas finales, {totalDolls} personajes).',
    fillDoneNotice: 'La resistencia y los suministros de la sala de despacho están al máximo.',
    savedNotice: 'Sala de despacho guardada (nivel {lv}, {weekly} expediciones esta semana).',
  },
  ko: {
    title: '통제실',
    subtitle: '진행 중인 20시간 파견 및 인형 평가를 즉시 완료하고 동기화 조건을 확인하거나 레벨과 생산량을 조정합니다.',
    uidLabel: '계정 UID',
    loadBtn: '상태 불러오기',
    statLevel: '통제실 레벨',
    statSyncExp: '동기화 데이터(호감도)',
    statMat: '건설 자재(191001)',
    statWeekly: '주간 파견',
    statExamine: '평가',
    statProd: '체력 / 회복량',
    maxed: '최대',
    needCost: '다음 레벨 {n}',
    syncExpShort: '동기화 데이터가 {cur}로 다음 레벨에 필요한 {req}보다 적습니다. 계정 탭에서 인형 호감도를 올리세요.',
    activeDispatchesTitle: '진행 중인 파견 ({count})',
    noDispatches: '진행 중인 파견이 없습니다.',
    readyBadge: '완료',
    dollsLabel: '인형',
    finishDispatchesBtn: '진행 중인 파견 즉시 완료',
    completeExamineBtn: '모든 인형 평가 완료',
    fillProdBtn: '저장 체력과 생산량 채우기',
    levelLabel: '통제실 레벨 (1–{max})',
    weeklyLabel: '주간 완료 횟수 (0–999)',
    resetClaimsLabel: '주간 단계별 보상 수령 기록 초기화',
    saveBtn: '통제실 저장',
    reenterHint: '게임에서 통제실이 열려 있다면 나갔다가 다시 들어와 정산하세요.',
    uidInvalid: '올바른 계정 UID를 먼저 입력하세요.',
    loadedNotice: 'UID {uid}의 통제실을 불러왔습니다(Lv.{lv}, 파견 {cnt}건).',
    finishedNotice: '파견 {total}건 중 {finished}건을 완료했습니다. 게임에서 정산하세요.',
    finishedNoneNotice: '즉시 완료할 파견이 없습니다(전체 {total}건).',
    examineConfirm: '계정 {uid}의 모든 인형 평가를 완료하고 미수령 보상을 받으시겠습니까?',
    examineDoneNotice: '인형 {totalDolls}명의 평가 완료(과제 {tasks}개, 최종 보상 {finals}개 추가).',
    fillDoneNotice: '통제실의 저장 체력과 자재 생산량을 모두 채웠습니다.',
    savedNotice: '통제실을 저장했습니다(Lv.{lv}, 주간 파견 {weekly}건).',
  },
  ja: {
    title: 'コントロールルーム管理',
    subtitle: '進行中の20時間派遣を即時完了、全人形の評価任務を一括達成、同調データ確認・レベルや生産量を調整',
    uidLabel: 'アカウント UID',
    loadBtn: '状態読込',
    statLevel: '施設レベル',
    statSyncExp: '同調データ（好感度）',
    statMat: '複合建材 (191001)',
    statWeekly: '今週の派遣回数',
    statExamine: '派遣評価進捗',
    statProd: '備蓄スタミナ / 生産',
    maxed: '最大',
    needCost: '次Lv必要 {n}',
    syncExpShort: '注意：現在の同調データ {cur} < 次レベル必要値 {req}。アカウント画面で人形の好感度を上げると強化できます。',
    activeDispatchesTitle: '進行中の派遣 ({count})',
    noDispatches: '現在進行中の派遣はありません。',
    readyBadge: '受取可',
    dollsLabel: '人形',
    finishDispatchesBtn: '現在の派遣を即時完了',
    completeExamineBtn: '全人形の評価任務を完了',
    fillProdBtn: '備蓄スタミナ・生産を満タンに',
    levelLabel: '施設レベル (1–{max})',
    weeklyLabel: '今週の派遣回数 (0–999)',
    resetClaimsLabel: '週間回数報酬の受取状態をリセット',
    saveBtn: '設定を保存',
    reenterHint: 'ゲーム内でコントロールルームを開いている場合は、一度戻って入り直すと即時反映されます。',
    uidInvalid: '有効なアカウント UID を入力してください。',
    loadedNotice: 'UID {uid} のコントロールルームを読み込みました（Lv.{lv}、進行中 {cnt} 件）。',
    finishedNotice: '{finished}/{total} 件の派遣を即時完了にしました。ゲーム内で受け取ってください。',
    finishedNoneNotice: '完了対象の進行中派遣はありませんでした（合計 {total} 件）。',
    examineConfirm: 'アカウント {uid} の全人形評価任務を完了し、未受取報酬を付与しますか？',
    examineDoneNotice: '全評価任務を完了しました（新規 {tasks} 任務、最終報酬 {finals} 件 / 全 {totalDolls} 体）。',
    fillDoneNotice: '備蓄スタミナと生産物資を上限まで補充しました。',
    savedNotice: 'コントロールルーム設定を保存しました（Lv.{lv}、今週派遣 {weekly} 回）。',
  },
} as const;

function formatDuration(sec: number): string {
  const s = Math.max(0, Math.floor(sec));
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const r = s % 60;
  return `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:${String(r).padStart(2, '0')}`;
}

export default function ControlRoomOpsCard(props: {
  language: Language;
  connected: boolean;
  busy: boolean;
  initialUid?: string;
  request: <T = unknown>(method: 'GET' | 'POST' | 'DELETE', path: string, body?: unknown) => Promise<T>;
  notify: (msg: string, error?: boolean) => void;
  setLastAction: (msg: string) => void;
}) {
  const t = (k: keyof typeof copy.zh, params?: Record<string, string | number>) => {
    let s: string = copy[props.language][k] ?? copy.en[k];
    if (params) for (const [name, val] of Object.entries(params)) s = s.replaceAll(`{${name}}`, String(val));
    return s;
  };

  const [uid, setUid] = createSignal(props.initialUid || '');
  const [working, setWorking] = createSignal(false);
  const [status, setStatus] = createSignal<ControlRoomStatus | null>(null);
  const [draftLevel, setDraftLevel] = createSignal('1');
  const [draftWeekly, setDraftWeekly] = createSignal('0');
  const [resetClaims, setResetClaims] = createSignal(false);

  const parsedUid = () => {
    const n = Number(uid());
    return Number.isInteger(n) && n > 0 ? n : 0;
  };

  async function loadStatus(silent = false) {
    const nUid = parsedUid();
    if (!nUid) return props.notify(t('uidInvalid'), true);
    setWorking(true);
    try {
      const data = await props.request<ControlRoomStatus>('GET', `accounts/${nUid}/controlroom`);
      setStatus(data);
      setDraftLevel(String(data.level));
      setDraftWeekly(String(data.weeklyCompleted));
      setResetClaims(false);
      props.setLastAction(`ControlRoom #${nUid} · Lv.${data.level}`);
      if (!silent) props.notify(t('loadedNotice', { uid: nUid, lv: data.level, cnt: data.dispatches.length }));
    } catch (e) {
      props.notify(String(e), true);
    } finally {
      setWorking(false);
    }
  }

  async function finishDispatches() {
    const nUid = parsedUid();
    if (!nUid) return props.notify(t('uidInvalid'), true);
    setWorking(true);
    try {
      const res = await props.request<{ finished: number; total: number }>('POST', `accounts/${nUid}/controlroom/finish-dispatches`, {});
      props.setLastAction(`ControlRoom finish-dispatches #${nUid} (${res.finished}/${res.total})`);
      props.notify(
        res.finished > 0
          ? t('finishedNotice', { finished: res.finished, total: res.total })
          : t('finishedNoneNotice', { total: res.total }),
      );
      await loadStatus(true);
    } catch (e) {
      props.notify(String(e), true);
    } finally {
      setWorking(false);
    }
  }

  async function completeExamine() {
    const nUid = parsedUid();
    if (!nUid) return props.notify(t('uidInvalid'), true);
    if (!window.confirm(t('examineConfirm', { uid: nUid }))) return;
    setWorking(true);
    try {
      const res = await props.request<{ newTasks: number; newFinals: number; totalDolls: number }>(
        'POST',
        `accounts/${nUid}/controlroom/complete-examine`,
        {},
      );
      props.setLastAction(`ControlRoom complete-examine #${nUid} (+${res.newTasks}/${res.newFinals})`);
      props.notify(t('examineDoneNotice', { tasks: res.newTasks, finals: res.newFinals, totalDolls: res.totalDolls }));
      await loadStatus(true);
    } catch (e) {
      props.notify(String(e), true);
    } finally {
      setWorking(false);
    }
  }

  async function fillProduction() {
    const nUid = parsedUid();
    if (!nUid) return props.notify(t('uidInvalid'), true);
    setWorking(true);
    try {
      await props.request('POST', `accounts/${nUid}/controlroom/update`, { fillProduction: true });
      props.setLastAction(`ControlRoom fill-production #${nUid}`);
      props.notify(t('fillDoneNotice'));
      await loadStatus(true);
    } catch (e) {
      props.notify(String(e), true);
    } finally {
      setWorking(false);
    }
  }

  async function saveSettings(e: SubmitEvent) {
    e.preventDefault();
    const nUid = parsedUid();
    if (!nUid) return props.notify(t('uidInvalid'), true);
    const maxLv = status()?.maxLevel ?? 36;
    const lv = Math.min(maxLv, Math.max(1, Number.parseInt(draftLevel(), 10) || 1));
    const weekly = Math.min(999, Math.max(0, Number.parseInt(draftWeekly(), 10) || 0));
    setWorking(true);
    try {
      await props.request('POST', `accounts/${nUid}/controlroom/update`, {
        level: lv,
        weeklyCompleted: weekly,
        resetWeeklyClaims: resetClaims(),
      });
      props.setLastAction(`ControlRoom update #${nUid} · Lv.${lv}`);
      props.notify(t('savedNotice', { lv, weekly }));
      await loadStatus(true);
    } catch (err) {
      props.notify(String(err), true);
    } finally {
      setWorking(false);
    }
  }

  const disabled = () => !props.connected || props.busy || working();

  return (
    <section class="surface-card operation-card col-span-2">
      <div class="operation-heading">
        <span class="operation-icon aqua"><Building2 size={18}/></span>
        <div><h3>{t('title')}</h3><p>{t('subtitle')}</p></div>
        <span class="operation-number">07</span>
      </div>

      {/* UID bar + quick one-click buttons */}
      <div class="flex flex-wrap items-end gap-2">
        <label class="field-label !mb-0 w-40">
          {t('uidLabel')}
          <input
            class="input-field"
            inputmode="numeric"
            placeholder="2"
            value={uid()}
            onInput={(e) => setUid(e.currentTarget.value)}
          />
        </label>
        <button type="button" class="quiet-button h-[39px]" disabled={disabled()} onClick={() => void loadStatus(false)}>
          {working() ? <LoaderCircle class="animate-spin" size={14}/> : <RefreshCw size={14}/>} {t('loadBtn')}
        </button>
        <button type="button" class="primary-button h-[39px]" disabled={disabled()} onClick={() => void finishDispatches()}>
          <Clock size={14}/> {t('finishDispatchesBtn')}
        </button>
        <button type="button" class="quiet-button h-[39px]" disabled={disabled()} onClick={() => void completeExamine()}>
          <Sparkles size={14}/> {t('completeExamineBtn')}
        </button>
        <button type="button" class="quiet-button h-[39px]" disabled={disabled()} onClick={() => void fillProduction()}>
          <Zap size={14}/> {t('fillProdBtn')}
        </button>
      </div>

      <Show when={status()}>{(st) => {
        const expShort = () => st().nextLevelExp > 0 && st().syncExp < st().nextLevelExp;
        return (
          <div class="mt-4 flex flex-col gap-3">
            <div class="grid grid-cols-6 gap-2">
              <div class="metric-tile">
                <span>{t('statLevel')}</span>
                <b>Lv.{st().level}/{st().maxLevel}</b>
              </div>
              <div class="metric-tile">
                <span>{t('statSyncExp')}</span>
                <b class={expShort() ? 'text-amber-300' : 'text-emerald-300'}>
                  {st().syncExp}{st().nextLevelExp > 0 ? `/${st().nextLevelExp}` : ` (${t('maxed')})`}
                </b>
              </div>
              <div class="metric-tile">
                <span>{t('statMat')}</span>
                <b>
                  {st().buildingMaterials.toLocaleString()}
                  <Show when={st().nextLevelCost > 0}>
                    <small class="ml-1 text-[10px] font-normal text-ice-400">({t('needCost', { n: st().nextLevelCost })})</small>
                  </Show>
                </b>
              </div>
              <div class="metric-tile">
                <span>{t('statWeekly')}</span>
                <b>{st().weeklyCompleted}/25 <small class="text-[10px] font-normal text-ice-400">({st().claimedMilestones}/4)</small></b>
              </div>
              <div class="metric-tile">
                <span>{t('statExamine')}</span>
                <b>{st().examineFinalsClaimed}/{st().examineFinalsTotal} <small class="text-[10px] font-normal text-ice-400">({st().examineTasksClaimed}/{st().examineTasksTotal})</small></b>
              </div>
              <div class="metric-tile">
                <span>{t('statProd')}</span>
                <b>{st().staminaUnits}/{st().staminaCap}{st().gainItem ? ` · ${st().gainUnits}/${st().gainCap}` : ''}</b>
              </div>
            </div>

            <Show when={expShort()}>
              <div class="rounded-lg border border-amber-400/35 bg-amber-500/10 px-3 py-2 text-[11px] text-amber-200">
                {t('syncExpShort', { cur: st().syncExp, req: st().nextLevelExp })}
              </div>
            </Show>

            {/* Active Dispatches List */}
            <div class="rounded-lg border border-white/[0.08] bg-[#141719] p-3">
              <div class="mb-2 flex items-center justify-between text-[11px] font-bold uppercase tracking-wider text-aqua-300">
                <span>{t('activeDispatchesTitle', { count: st().dispatches.length })}</span>
              </div>
              <Show when={st().dispatches.length > 0} fallback={<div class="text-[11px] text-ice-500">{t('noDispatches')}</div>}>
                <div class="grid grid-cols-2 gap-2">
                  <For each={st().dispatches}>{(d) => (
                    <div class="flex items-center justify-between gap-2 rounded-lg border border-white/[0.06] bg-[#191d20] px-3 py-2 text-[11px]">
                      <div class="min-w-0">
                        <div class="truncate font-semibold text-white">{d.placeName} <code class="text-[10px] text-ice-500">#{d.placeId}</code></div>
                        <div class="mt-0.5 text-[10px] text-ice-400">{t('dollsLabel')}: {d.guns.join(', ')}</div>
                      </div>
                      <span class={`shrink-0 rounded border px-2 py-0.5 font-mono text-[10px] font-bold ${d.ready ? 'border-emerald-400/40 bg-emerald-500/15 text-emerald-300' : 'border-amber-400/30 bg-amber-500/10 text-amber-200'}`}>
                        {d.ready ? t('readyBadge') : formatDuration(d.remainingSec)}
                      </span>
                    </div>
                  )}</For>
                </div>
              </Show>
            </div>

            {/* Direct Level / Weekly Count Settings */}
            <form class="flex flex-wrap items-end gap-3 rounded-lg border border-white/[0.08] bg-[#141719] p-3" onSubmit={saveSettings}>
              <label class="field-label !mb-0 w-44">
                {t('levelLabel', { max: st().maxLevel })}
                <input class="input-field" type="number" min="1" max={st().maxLevel} value={draftLevel()} onInput={(e) => setDraftLevel(e.currentTarget.value)}/>
              </label>
              <label class="field-label !mb-0 w-48">
                {t('weeklyLabel')}
                <input class="input-field" type="number" min="0" max="999" value={draftWeekly()} onInput={(e) => setDraftWeekly(e.currentTarget.value)}/>
              </label>
              <label class="mb-2 flex items-center gap-2 text-[12px] text-ice-300">
                <input type="checkbox" checked={resetClaims()} onChange={(e) => setResetClaims(e.currentTarget.checked)}/>
                {t('resetClaimsLabel')}
              </label>
              <button type="submit" class="primary-button ml-auto h-[39px]" disabled={disabled()}>
                <Check size={14}/> {t('saveBtn')}
              </button>
            </form>
          </div>
        );
      }}</Show>

      <div class="mt-3 text-[11px] text-ice-500">{t('reenterHint')}</div>
    </section>
  );
}
