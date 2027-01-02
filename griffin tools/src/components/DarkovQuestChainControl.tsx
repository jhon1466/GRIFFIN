import { For, Show, createEffect, createMemo, createSignal, on, onCleanup } from 'solid-js';
import {
  AlertTriangle, CheckCircle2, ChevronDown, ChevronUp, GitBranch, LoaderCircle,
  RefreshCw, RotateCcw, Search, Undo2,
} from 'lucide-solid';
import type { Language } from '../i18n';

type JumpMode = 'active' | 'before' | 'completed' | 'reset_all';

type QuestChapter = {
  chapter: number;
  title: string;
  total: number;
  claimed: number;
  active: number;
};

type QuestViewItem = {
  id: number;
  name: string;
  questType: number;
  chapter: number;
  chapterTitle: string;
  displayOrder: number;
  minWorldLevel: number;
  prerequisites: number[];
  dependents: number[];
  unlocksHero: number;
  hasLobbyAutoConditions: boolean;
  status: 'claimed' | 'active' | 'available' | 'locked';
  doneSteps: number;
  totalSteps: number;
};

type QuestSnapshotResponse = {
  uid: number;
  online: boolean;
  inRaid: boolean;
  worldLevel: number;
  heroes: number[];
  summary: {
    totalCount: number;
    claimedCount: number;
    activeCount: number;
    currentActiveIds: number[];
    preservedWeeklyCount: number;
  };
  chapters: QuestChapter[];
  quests: QuestViewItem[];
};

type QuestRef = { id: number; name: string; chapter: number; questType: number };
type CleanedItem = { container: string; slot: number; itemId: number; count: number };
type ResetGate = { stage: number; iobjCfg: number; previousState: number };

type QuestJumpResponse = {
  uid: number;
  online: boolean;
  inRaid: boolean;
  dryRun: boolean;
  targetQuestId: number;
  targetName: string;
  mode: JumpMode;
  willClaim: QuestRef[];
  willReset: QuestRef[];
  willActivate: QuestRef[];
  cleanedQuestItems: CleanedItem[];
  resetGates: ResetGate[];
  worldLevelBefore: number;
  worldLevelAfter: number;
  heroesAdded: number[];
  heroesRemoved: number[];
  autoCompletedSteps: number[];
  preservedWeeklyCount: number;
  loop2ResetIds: number[];
};

type Props = {
  language: Language;
  connected: boolean;
  busy: boolean;
  target: string;
  loadedUid?: number;
  inRaid?: boolean;
  request: <T = unknown>(method: 'GET' | 'POST' | 'DELETE', path: string, body?: unknown) => Promise<T>;
  notify: (msg: string, error?: boolean) => void;
  setLastAction: (msg: string) => void;
  onApplied: () => Promise<void>;
};

const HERO_NAMES: Record<Language, Record<number, string>> = {
  zh: { 1017: '闪电', 1056: '莱娅', 1015: '维普蕾', 1034: '玛绮朵' },
  en: { 1017: 'Groza', 1056: 'Leva', 1015: 'Vepley', 1034: 'Macchiato' },
  es: { 1017: 'Groza', 1056: 'Leva', 1015: 'Vepley', 1034: 'Macchiato' },
  ja: { 1017: 'グローザ', 1056: 'リヴァ', 1015: 'ヴェプリー', 1034: 'マキアート' },
  ko: { 1017: '그로자', 1056: '리바', 1015: '베프리', 1034: '마키아토' },
};

const labels = {
  zh: {
    title: '任务链跳转 / 回退',
    link: '请先加载目标账号存档',
    offline: '请先连接服务器',
    loading: '正在加载任务链…',
    error: '任务链读取失败，请刷新重试',
    progress: '已完成 {claimed}/{total}',
    activeNow: '当前进行中：{names}',
    noneActive: '当前无进行中主线',
    expand: '展开编辑器',
    collapse: '收起',
    refresh: '刷新任务链',
    refreshBtn: '刷新任务链',
    refreshedNotice: '已刷新任务链（已完成 {claimed}/{total} · {active}）',
    updatedAt: '更新于 {time}',
    inRaidWarn: '该账号当前正在局内战斗中，仅支持预览变更；请撤离返回大厅后再应用。',
    allChapters: '全部',
    searchPlaceholder: '搜索任务名或 ID（如 2-10、1210）',
    typeMain: '主线',
    typeSide: '支线',
    typeEw: '专武',
    statusClaimed: '已完成',
    statusActive: '进行中 {d}/{t}',
    statusAvailable: '可接取',
    statusLocked: '未解锁',
    depthBadge: '深度{n}+',
    pickHint: '请在左侧点选目标任务，右侧将自动计算前置完成与后续重置清单。',
    prereqLabel: '直接前置：',
    prereqNone: '无（起始任务）',
    modeTitle: '目标状态',
    modeActive: '跳转到此任务（已接取 · 未完成）',
    modeBefore: '退回到此任务前（待接取）',
    modeCompleted: '标记此任务已完成',
    optsTitle: '关联状态处理',
    optCleanItems: '清理任务道具 (302255xxx)',
    optCleanItemsTip: '清理已回退任务的任务道具 (302255xxx)',
    optResetGates: '重置大门/交互状态 (如 1-2)',
    optResetGatesTip: '重置已回退任务的大门/交互状态（如 1-2 仓库门）',
    optSyncWl: '自动提升探遗深度至要求',
    optSyncWlTip: '自动提升探遗深度至前置要求',
    optRemoveHeroes: '移除未解锁剧情人形 (慎重)',
    optRemoveHeroesTip: '同时移除未达解锁任务的剧情人形（慎重：仅测试招募流程时勾选）',
    previewTitle: '变更预览（未写入存档）',
    previewLoading: '正在计算依赖与回退范围…',
    willResetTitle: '将被重置为未完成（{n} 项）',
    willClaimTitle: '将被设为已完成（{n} 项）',
    willActivateTitle: '将被激活为当前任务（{n} 项）',
    noChanges: '与当前任务状态一致，无需变更。',
    sideEffectsTitle: '关联变更与保护',
    cleanedItems: '清理任务道具：{list}',
    resetGates: '重置交互门锁：{list}',
    wlChange: '探遗深度：{from} → {to}',
    heroesAdded: '自动解锁人形：{list}',
    heroesRemoved: '移除未达解锁人形：{list}',
    autoSteps: '提示：大厅条件自动推进步骤：{list}',
    weeklyKept: '周常任务（f5=4）：保留 {n} 项不受影响',
    loop2Cleared: '同步清理二周目残留：{list}',
    applyBtn: '应用任务链状态',
    resetAllBtn: '重置全部主线',
    applyConfirm: '确认修改 UID {uid} 的任务链至【{name}】？\n\n模式：{mode}\n设为已完成：{claim} 项\n重置为未完成：{reset} 项\n清理任务道具：{items} 项\n重置门锁：{gates} 项',
    resetAllPrompt: '将清空 UID {uid} 的全部主线/支线/专武任务（保留周常任务与普通装备），并重置 1-2 门锁。\n请输入完整 UID {uid} 确认：',
    appliedNotice: 'UID {uid} 任务链已更新至【{name}】（完成 +{claim}，重置 {reset}）。',
  },
  en: {
    title: 'Quest chain jump / rollback',
    link: 'Load target account first',
    offline: 'Connect to server first',
    loading: 'Loading quest chain…',
    error: 'Failed to load quest chain. Retry.',
    progress: 'Done {claimed}/{total}',
    activeNow: 'Active: {names}',
    noneActive: 'No active story quest',
    expand: 'Expand editor',
    collapse: 'Collapse',
    refresh: 'Refresh quests',
    refreshBtn: 'Refresh quests',
    refreshedNotice: 'Refreshed quests ({claimed}/{total} done · {active})',
    updatedAt: 'Updated {time}',
    inRaidWarn: 'Player is in a raid. Preview works; extract to lobby before applying.',
    allChapters: 'All',
    searchPlaceholder: 'Search quest name or ID (e.g. 2-10, 1210)',
    typeMain: 'Main',
    typeSide: 'Side',
    typeEw: 'EW',
    statusClaimed: 'Done',
    statusActive: 'Active {d}/{t}',
    statusAvailable: 'Ready',
    statusLocked: 'Locked',
    depthBadge: 'Depth {n}+',
    pickHint: 'Select a quest on the left to preview exact DAG prerequisites and resets.',
    prereqLabel: 'Prerequisites: ',
    prereqNone: 'None (start)',
    modeTitle: 'Target state',
    modeActive: 'Jump here (accepted, incomplete)',
    modeBefore: 'Rollback before quest (ready to accept)',
    modeCompleted: 'Mark quest completed',
    optsTitle: 'Side effects',
    optCleanItems: 'Clean quest items (302255xxx) of reset quests',
    optResetGates: 'Reset gates/iobjs of reset quests (e.g. 1-2 gate)',
    optSyncWl: 'Raise Depth (WorldLevel) if required',
    optRemoveHeroes: 'Remove unreached story dolls (for recruit tests only)',
    previewTitle: 'Dry-run diff preview',
    previewLoading: 'Computing DAG changes…',
    willResetTitle: 'Will reset to incomplete ({n})',
    willClaimTitle: 'Will mark completed ({n})',
    willActivateTitle: 'Will activate ({n})',
    noChanges: 'Already matches target state.',
    sideEffectsTitle: 'Side effects & safety',
    cleanedItems: 'Cleaned quest items: {list}',
    resetGates: 'Reset gates: {list}',
    wlChange: 'Depth: {from} → {to}',
    heroesAdded: 'Dolls unlocked: {list}',
    heroesRemoved: 'Dolls removed: {list}',
    autoSteps: 'Note: lobby auto-completed steps: {list}',
    weeklyKept: 'Weekly quests (f5=4): {n} preserved',
    loop2Cleared: 'Cleared Loop-2 leftovers: {list}',
    applyBtn: 'Apply quest chain',
    resetAllBtn: 'Reset all story',
    applyConfirm: 'Apply quest chain for UID {uid} to [{name}]?\n\nMode: {mode}\nComplete: {claim}\nReset: {reset}\nClean items: {items}\nReset gates: {gates}',
    resetAllPrompt: 'Reset ALL story/side/EW quests for UID {uid} (keeps weekly quests & gear)?\nType UID {uid} to confirm:',
    appliedNotice: 'Updated UID {uid} quest chain to [{name}] (+{claim} done, {reset} reset).',
  },
  es: {
    title: 'Salto / retroceso de misiones',
    link: 'Carga la cuenta de destino',
    offline: 'Conecta al servidor primero',
    loading: 'Cargando misiones…',
    error: 'Error al cargar misiones.',
    progress: 'Hechas {claimed}/{total}',
    activeNow: 'Activas: {names}',
    noneActive: 'Sin misión principal activa',
    expand: 'Abrir editor',
    collapse: 'Contraer',
    refresh: 'Actualizar misiones',
    refreshBtn: 'Actualizar',
    refreshedNotice: 'Misiones actualizadas ({claimed}/{total} · {active})',
    updatedAt: 'Actualizado {time}',
    inRaidWarn: 'El jugador está en incursión. Solo vista previa; vuelve a la sala para aplicar.',
    allChapters: 'Todas',
    searchPlaceholder: 'Buscar misión o ID (ej. 2-10, 1210)',
    typeMain: 'Prin.',
    typeSide: 'Sec.',
    typeEw: 'Arma',
    statusClaimed: 'Hecha',
    statusActive: 'Activa {d}/{t}',
    statusAvailable: 'Lista',
    statusLocked: 'Bloq.',
    depthBadge: 'Prof. {n}+',
    pickHint: 'Selecciona una misión a la izquierda para previsualizar el cambio.',
    prereqLabel: 'Requisitos: ',
    prereqNone: 'Ninguno',
    modeTitle: 'Estado objetivo',
    modeActive: 'Saltar aquí (aceptada, sin completar)',
    modeBefore: 'Antes de esta misión (lista para aceptar)',
    modeCompleted: 'Marcar completada',
    optsTitle: 'Opciones adicionales',
    optCleanItems: 'Limpiar objetos de misión (302255xxx)',
    optResetGates: 'Reiniciar puertas de misiones revertidas (ej. 1-2)',
    optSyncWl: 'Subir profundidad si hace falta',
    optRemoveHeroes: 'Quitar dolls de historia no alcanzadas',
    previewTitle: 'Vista previa de cambios',
    previewLoading: 'Calculando dependencias…',
    willResetTitle: 'Se reiniciarán ({n})',
    willClaimTitle: 'Se completarán ({n})',
    willActivateTitle: 'Se activarán ({n})',
    noChanges: 'Sin cambios necesarios.',
    sideEffectsTitle: 'Efectos y protección',
    cleanedItems: 'Objetos limpiados: {list}',
    resetGates: 'Puertas reiniciadas: {list}',
    wlChange: 'Profundidad: {from} → {to}',
    heroesAdded: 'Dolls añadidas: {list}',
    heroesRemoved: 'Dolls quitadas: {list}',
    autoSteps: 'Pasos autocompletados en sala: {list}',
    weeklyKept: 'Semanales (f5=4): {n} intactas',
    loop2Cleared: 'Restos vuelta 2 limpiados: {list}',
    applyBtn: 'Aplicar cadena',
    resetAllBtn: 'Reiniciar historia',
    applyConfirm: '¿Cambiar misiones de UID {uid} a [{name}]?\n\nModo: {mode}\nCompletar: {claim}\nReiniciar: {reset}\nObjetos: {items}\nPuertas: {gates}',
    resetAllPrompt: '¿Reiniciar TODA la historia de UID {uid}?\nEscribe UID {uid}:',
    appliedNotice: 'Misiones de UID {uid} actualizadas a [{name}] (+{claim}, -{reset}).',
  },
  ja: {
    title: '任務チェーン移動 / 巻戻し',
    link: '対象アカウントを読み込んでください',
    offline: '先にサーバーへ接続してください',
    loading: '任務データ読込中…',
    error: '任務データの取得に失敗しました',
    progress: '完了 {claimed}/{total}',
    activeNow: '進行中：{names}',
    noneActive: '進行中のメイン任務なし',
    expand: 'エディタを開く',
    collapse: '閉じる',
    refresh: '任務を更新',
    refreshBtn: '任務を更新',
    refreshedNotice: '任務を更新しました（完了 {claimed}/{total} · {active}）',
    updatedAt: '{time} 更新',
    inRaidWarn: '出撃中はプレビューのみ可能です。ロビーに戻ってから適用してください。',
    allChapters: 'すべて',
    searchPlaceholder: '任務名または ID 検索（例: 2-10, 1210）',
    typeMain: 'メイン',
    typeSide: 'サブ',
    typeEw: '専武',
    statusClaimed: '完了',
    statusActive: '進行 {d}/{t}',
    statusAvailable: '受注可',
    statusLocked: '未解放',
    depthBadge: '深度{n}+',
    pickHint: '左から目標任務を選ぶと、前提と巻戻し対象を自動計算します。',
    prereqLabel: '前提任務：',
    prereqNone: 'なし',
    modeTitle: '目標状態',
    modeActive: 'ここへ移動（受注済み・未完了）',
    modeBefore: '直前へ戻す（未受注）',
    modeCompleted: '完了済みにする',
    optsTitle: '関連状態オプション',
    optCleanItems: '巻戻した任務の専用アイテムを削除 (302255xxx)',
    optResetGates: '巻戻した任務の扉状態を初期化（1-2 等）',
    optSyncWl: '必要に応じて探索深度を自動引き上げ',
    optRemoveHeroes: '未到達のストーリー人形を削除（慎重）',
    previewTitle: '変更プレビュー（未保存）',
    previewLoading: '依存関係を計算中…',
    willResetTitle: '未完了へリセット（{n}件）',
    willClaimTitle: '完了に設定（{n}件）',
    willActivateTitle: '有効化（{n}件）',
    noChanges: '現在の状態と同じです。',
    sideEffectsTitle: '関連変更と保護',
    cleanedItems: '削除アイテム：{list}',
    resetGates: '初期化扉：{list}',
    wlChange: '深度：{from} → {to}',
    heroesAdded: '解放人形：{list}',
    heroesRemoved: '削除人形：{list}',
    autoSteps: 'ロビー自動進行ステップ：{list}',
    weeklyKept: '週間任務 (f5=4)：{n}件を保持',
    loop2Cleared: '2周目残存クリア：{list}',
    applyBtn: '任務状態を適用',
    resetAllBtn: '全メイン任務初期化',
    applyConfirm: 'UID {uid} の任務を【{name}】へ変更しますか？\n\nモード：{mode}\n完了：{claim}件\nリセット：{reset}件\nアイテム削除：{items}件\n扉初期化：{gates}件',
    resetAllPrompt: 'UID {uid} の全メイン/サブ/専武任務を初期化します。\nUID {uid} を入力してください：',
    appliedNotice: 'UID {uid} を【{name}】へ更新しました（+{claim} / リセット {reset}）。',
  },
  ko: {
    title: '퀘스트 체인 이동 / 되돌리기',
    link: '대상 계정을 먼저 불러오세요',
    offline: '먼저 서버에 연결하세요',
    loading: '퀘스트 불러오는 중…',
    error: '퀘스트 조회 실패',
    progress: '완료 {claimed}/{total}',
    activeNow: '진행 중: {names}',
    noneActive: '진행 중인 메인 퀘스트 없음',
    expand: '편집기 열기',
    collapse: '접기',
    refresh: '새로고침',
    refreshBtn: '새로고침',
    refreshedNotice: '퀘스트 새로고침 완료 ({claimed}/{total} · {active})',
    updatedAt: '{time} 갱신',
    inRaidWarn: '전투 중에는 미리보기만 가능합니다. 로비 복귀 후 적용하세요.',
    allChapters: '전체',
    searchPlaceholder: '퀘스트 이름 또는 ID (예: 2-10, 1210)',
    typeMain: '메인',
    typeSide: '서브',
    typeEw: '전용',
    statusClaimed: '완료',
    statusActive: '진행 {d}/{t}',
    statusAvailable: '수락 가능',
    statusLocked: '잠김',
    depthBadge: '심도{n}+',
    pickHint: '왼쪽에서 목표 퀘스트를 선택하면 선행 및 초기화 목록이 계산됩니다.',
    prereqLabel: '선행: ',
    prereqNone: '없음',
    modeTitle: '목표 상태',
    modeActive: '여기로 이동 (수락됨·미완료)',
    modeBefore: '직전으로 되돌리기 (미수락)',
    modeCompleted: '완료로 표시',
    optsTitle: '연관 상태 처리',
    optCleanItems: '초기화 퀘스트 아이템 삭제 (302255xxx)',
    optResetGates: '초기화 퀘스트 문 상태 리셋 (1-2 등)',
    optSyncWl: '필요 시 심도 자동 상승',
    optRemoveHeroes: '미도달 스토리 인형 제거 (주의)',
    previewTitle: '변경 미리보기 (미저장)',
    previewLoading: '의존성 계산 중…',
    willResetTitle: '미완료로 초기화 ({n}개)',
    willClaimTitle: '완료로 설정 ({n}개)',
    willActivateTitle: '활성화 ({n}개)',
    noChanges: '변경 사항이 없습니다.',
    sideEffectsTitle: '연관 변경 및 보호',
    cleanedItems: '삭제 아이템: {list}',
    resetGates: '문 리셋: {list}',
    wlChange: '심도: {from} → {to}',
    heroesAdded: '해제 인형: {list}',
    heroesRemoved: '제거 인형: {list}',
    autoSteps: '로비 자동 완료 단계: {list}',
    weeklyKept: '주간 퀘스트 (f5=4): {n}개 유지',
    loop2Cleared: '2회차 잔존 정리: {list}',
    applyBtn: '퀘스트 상태 적용',
    resetAllBtn: '전체 스토리 초기화',
    applyConfirm: 'UID {uid} 퀘스트를 [{name}](으)로 변경할까요?\n\n모드: {mode}\n완료: {claim}\n초기화: {reset}\n아이템: {items}\n문: {gates}',
    resetAllPrompt: 'UID {uid}의 모든 스토리를 초기화합니다.\nUID {uid} 입력:',
    appliedNotice: 'UID {uid} 퀘스트를 [{name}](으)로 변경했습니다 (+{claim}, -{reset}).',
  },
} as const;

export default function DarkovQuestChainControl(props: Props) {
  const l = () => labels[props.language] ?? labels.en;
  const heroMap = () => HERO_NAMES[props.language] ?? HERO_NAMES.en;
  const heroName = (id: number) => heroMap()[id] ?? `#${id}`;
  const sep = () => (props.language === 'zh' || props.language === 'ja' ? '、' : ', ');
  const chapterTitle = (ch: QuestChapter) => {
    switch (props.language) {
      case 'zh': return ch.chapter === 7 ? '专武 · 银铁血狐' : `第 ${ch.chapter} 章`;
      case 'es': return ch.chapter === 7 ? 'Arma excl.' : `Cap. ${ch.chapter}`;
      case 'ja': return ch.chapter === 7 ? '専武' : `第${ch.chapter}章`;
      case 'ko': return ch.chapter === 7 ? '전용무기' : `제${ch.chapter}장`;
      default: return ch.chapter === 7 ? 'EW · Silver Fox' : `Ch. ${ch.chapter}`;
    }
  };
  const fmt = (key: keyof typeof labels.zh, params?: Record<string, string | number>) => {
    let s: string = l()[key] ?? labels.en[key];
    if (params) for (const [k, v] of Object.entries(params)) s = s.replaceAll(`{${k}}`, String(v));
    return s;
  };

  const linked = createMemo(() => {
    const id = props.loadedUid;
    return props.connected && id && Number.isInteger(id) && id > 0 && id <= 0xffffffff
      && String(id) === props.target.trim() ? id : undefined;
  });

  const [expanded, setExpanded] = createSignal(false);
  const [snapshot, setSnapshot] = createSignal<QuestSnapshotResponse | null>(null);
  const [loading, setLoading] = createSignal(false);
  const [loadFailed, setLoadFailed] = createSignal(false);
  const [lastSyncedAt, setLastSyncedAt] = createSignal('');

  const [activeChapter, setActiveChapter] = createSignal<number>(0);
  const [search, setSearch] = createSignal('');
  const [selectedId, setSelectedId] = createSignal<number>(0);
  const [mode, setMode] = createSignal<'active' | 'before' | 'completed'>('active');
  const [cleanQuestItems, setCleanQuestItems] = createSignal(true);
  const [resetQuestGates, setResetQuestGates] = createSignal(true);
  const [syncWorldLevel, setSyncWorldLevel] = createSignal(true);
  const [removeUnreachedHeroes, setRemoveUnreachedHeroes] = createSignal(false);

  const [preview, setPreview] = createSignal<QuestJumpResponse | null>(null);
  const [previewBusy, setPreviewBusy] = createSignal(false);
  const [applying, setApplying] = createSignal(false);

  const isInRaid = () => !!(props.inRaid || snapshot()?.inRaid);

  let loadRev = 0;
  let previewRev = 0;

  async function loadQuests(silent = false) {
    const uid = linked();
    if (!uid) return;
    const rev = ++loadRev;
    setLoading(true);
    setLoadFailed(false);
    try {
      const data = await props.request<QuestSnapshotResponse>('GET', `accounts/${uid}/darkov/quests?_=${Date.now()}`);
      if (rev !== loadRev || linked() !== uid) return;
      setSnapshot(data);
      setLastSyncedAt(new Date().toLocaleTimeString());
      // Pre-select the first active quest's chapter once if nothing is chosen yet
      if (selectedId() === 0 && data.quests.length > 0) {
        const firstActive = data.quests.find((q) => q.status === 'active')
          ?? data.quests.find((q) => q.status === 'available');
        if (firstActive && activeChapter() === 0) {
          setActiveChapter(firstActive.chapter);
        }
      }
      if (expanded() && selectedId() > 0) {
        await refreshPreview();
      }
      if (!silent) {
        const names = data.summary.currentActiveIds.slice(0, 3)
          .map((id) => data.quests.find((q) => q.id === id)?.name ?? `#${id}`);
        if (data.summary.currentActiveIds.length > 3) names.push(`+${data.summary.currentActiveIds.length - 3}`);
        const activeText = names.length > 0 ? fmt('activeNow', { names: names.join(' / ') }) : l().noneActive;
        const msg = fmt('refreshedNotice', {
          claimed: data.summary.claimedCount,
          total: data.summary.totalCount,
          active: activeText,
        });
        props.setLastAction(msg);
        props.notify(msg);
        void props.onApplied();
      }
    } catch (e) {
      if (rev !== loadRev || linked() !== uid) return;
      setLoadFailed(true);
      if (!silent) props.notify(String(e), true);
    } finally {
      if (rev === loadRev) setLoading(false);
    }
  }

  async function refreshPreview() {
    const uid = linked();
    const targetId = selectedId();
    if (!uid || !targetId) {
      setPreview(null);
      return;
    }
    const rev = ++previewRev;
    setPreviewBusy(true);
    try {
      const res = await props.request<QuestJumpResponse>('POST', `accounts/${uid}/darkov/quests/jump`, {
        targetQuestId: targetId,
        mode: mode(),
        dryRun: true,
        cleanQuestItems: cleanQuestItems(),
        resetQuestGates: resetQuestGates(),
        syncWorldLevel: syncWorldLevel(),
        removeUnreachedHeroes: removeUnreachedHeroes(),
      });
      if (rev !== previewRev || linked() !== uid || selectedId() !== targetId) return;
      setPreview(res);
    } catch (e) {
      if (rev !== previewRev || linked() !== uid) return;
      setPreview(null);
      props.notify(String(e), true);
    } finally {
      if (rev === previewRev) setPreviewBusy(false);
    }
  }

  createEffect(on(linked, (uid) => {
    loadRev++;
    previewRev++;
    setSnapshot(null);
    setLoadFailed(false);
    setLastSyncedAt('');
    setSelectedId(0);
    setPreview(null);
    if (uid) void loadQuests(true);
  }));

  createEffect(on(
    [linked, expanded, selectedId, mode, cleanQuestItems, resetQuestGates, syncWorldLevel, removeUnreachedHeroes],
    ([uid, open, targetId]) => {
      if (uid && open && targetId > 0) void refreshPreview();
    },
  ));

  onCleanup(() => { loadRev++; previewRev++; });

  const questById = createMemo(() => new Map((snapshot()?.quests ?? []).map((q) => [q.id, q])));
  const selectedQuest = createMemo(() => questById().get(selectedId()));

  const filteredQuests = createMemo(() => {
    const list = snapshot()?.quests ?? [];
    const ch = activeChapter();
    const q = search().trim().toLowerCase();
    return list.filter((it) => {
      if (ch !== 0 && it.chapter !== ch) return false;
      if (!q) return true;
      return it.name.toLowerCase().includes(q) || String(it.id).includes(q);
    });
  });

  const activeNamesText = createMemo(() => {
    const snap = snapshot();
    if (!snap) return '';
    const names = snap.summary.currentActiveIds.slice(0, 3).map((id) => questById().get(id)?.name ?? `#${id}`);
    if (snap.summary.currentActiveIds.length > 3) names.push(`+${snap.summary.currentActiveIds.length - 3}`);
    return names.length > 0 ? fmt('activeNow', { names: names.join(' / ') }) : l().noneActive;
  });

  const headerStatus = () => {
    if (!props.connected) return l().offline;
    if (!linked()) return l().link;
    if (loadFailed()) return l().error;
    if (loading() && !snapshot()) return l().loading;
    const snap = snapshot();
    if (!snap) return l().loading;
    const base = `${fmt('progress', { claimed: snap.summary.claimedCount, total: snap.summary.totalCount })} · ${activeNamesText()}`;
    return lastSyncedAt() ? `${base} · ${fmt('updatedAt', { time: lastSyncedAt() })}` : base;
  };

  const modeLabel = (m: JumpMode) =>
    m === 'active' ? l().modeActive : m === 'before' ? l().modeBefore : m === 'completed' ? l().modeCompleted : l().resetAllBtn;

  async function applyJump(targetId: number, jumpMode: JumpMode) {
    const uid = linked();
    if (!uid || isInRaid() || applying()) return;

    if (jumpMode === 'reset_all') {
      const typed = window.prompt(fmt('resetAllPrompt', { uid }));
      if (typed !== String(uid)) return;
    } else {
      const p = preview();
      const targetName = selectedQuest()?.name ?? `#${targetId}`;
      const ok = window.confirm(fmt('applyConfirm', {
        uid,
        name: targetName,
        mode: modeLabel(jumpMode),
        claim: p?.willClaim.length ?? 0,
        reset: p?.willReset.length ?? 0,
        items: p?.cleanedQuestItems.length ?? 0,
        gates: p?.resetGates.length ?? 0,
      }));
      if (!ok) return;
    }

    setApplying(true);
    try {
      const res = await props.request<QuestJumpResponse>('POST', `accounts/${uid}/darkov/quests/jump`, {
        targetQuestId: targetId,
        mode: jumpMode,
        dryRun: false,
        cleanQuestItems: cleanQuestItems(),
        resetQuestGates: resetQuestGates(),
        syncWorldLevel: syncWorldLevel(),
        removeUnreachedHeroes: removeUnreachedHeroes(),
      });
      const msg = fmt('appliedNotice', {
        uid,
        name: res.targetName,
        claim: res.willClaim.length,
        reset: res.willReset.length,
      });
      props.setLastAction(msg);
      props.notify(msg);
      await loadQuests(true);
      await props.onApplied();
      if (jumpMode === 'reset_all') {
        setSelectedId(0);
        setPreview(null);
      } else {
        await refreshPreview();
      }
    } catch (e) {
      props.notify(String(e), true);
    } finally {
      setApplying(false);
    }
  }

  const hasDiff = () => {
    const p = preview();
    if (!p) return false;
    return p.willClaim.length > 0 || p.willReset.length > 0 || p.willActivate.length > 0
      || p.cleanedQuestItems.length > 0 || p.resetGates.length > 0
      || p.worldLevelAfter !== p.worldLevelBefore
      || p.heroesAdded.length > 0 || p.heroesRemoved.length > 0;
  };

  return (
    <section class="surface-card dv-quests" data-expanded={expanded() ? 'true' : 'false'} aria-label={l().title} aria-busy={loading() || applying()}>
      <div class="dv-quests-bar">
        <div class="dv-quests-meta">
          <h3 class="dv-heading">
            <GitBranch size={16}/>
            <span>{l().title}</span>
            <Show when={linked()}>{(id) => <code>UID {id()}</code>}</Show>
          </h3>
          <p classList={{ 'dv-story-error': loadFailed() }}>{headerStatus()}</p>
        </div>
        <div class="dv-quests-actions">
          <button
            type="button"
            class="quiet-button dv-quests-btn"
            aria-label={l().refresh}
            title={l().refresh}
            disabled={!linked() || loading() || applying()}
            onClick={() => void loadQuests(false)}
          >
            <RefreshCw size={14} classList={{ 'animate-spin': loading() }}/>
            <span>{l().refreshBtn}</span>
          </button>
          <button
            type="button"
            class="quiet-button dv-quests-btn"
            disabled={!linked()}
            aria-expanded={expanded()}
            onClick={() => setExpanded((v) => !v)}
          >
            {expanded() ? <ChevronUp size={14}/> : <ChevronDown size={14}/>}
            <span>{expanded() ? l().collapse : l().expand}</span>
          </button>
        </div>
      </div>

      <Show when={expanded() && linked()}>
        <div class="dv-quests-body">
          <Show when={isInRaid()}>
            <div class="dv-quests-warn">
              <AlertTriangle size={14}/>
              <span>{l().inRaidWarn}</span>
            </div>
          </Show>

          <div class="dv-quests-grid">
            {/* Left column: chapters + search + quest DAG list */}
            <div class="dv-quests-left">
              <div class="dv-quests-tabs" role="tablist">
                <button
                  type="button"
                  role="tab"
                  aria-selected={activeChapter() === 0}
                  classList={{ active: activeChapter() === 0 }}
                  onClick={() => setActiveChapter(0)}
                >
                  {l().allChapters} <b>{snapshot()?.summary.totalCount ?? 0}</b>
                </button>
                <For each={snapshot()?.chapters ?? []}>{(ch) => (
                  <button
                    type="button"
                    role="tab"
                    aria-selected={activeChapter() === ch.chapter}
                    classList={{ active: activeChapter() === ch.chapter }}
                    onClick={() => setActiveChapter(ch.chapter)}
                  >
                    {chapterTitle(ch)} <b>{ch.claimed}/{ch.total}</b>
                  </button>
                )}</For>
              </div>

              <div class="dv-quests-search">
                <Search size={13}/>
                <input
                  type="search"
                  placeholder={l().searchPlaceholder}
                  value={search()}
                  onInput={(e) => setSearch(e.currentTarget.value)}
                />
              </div>

              <div class="dv-quests-list">
                <For each={filteredQuests()}>{(q) => {
                  const selected = () => selectedId() === q.id;
                  const typeLabel = () => q.questType === 1 ? l().typeMain : q.questType === 2 ? l().typeSide : l().typeEw;
                  const statusLabel = () => q.status === 'claimed'
                    ? l().statusClaimed
                    : q.status === 'active'
                      ? fmt('statusActive', { d: q.doneSteps, t: q.totalSteps })
                      : q.status === 'available'
                        ? l().statusAvailable
                        : l().statusLocked;
                  return (
                    <button
                      type="button"
                      class="dv-qrow"
                      data-status={q.status}
                      aria-pressed={selected()}
                      onClick={() => setSelectedId(q.id)}
                    >
                      <span class="dv-qstatus" data-status={q.status}>{statusLabel()}</span>
                      <span class="dv-qtype" data-type={q.questType}>{typeLabel()}</span>
                      <span class="dv-qname">{q.name}</span>
                      <Show when={q.unlocksHero > 0 && heroMap()[q.unlocksHero]}>
                        <span class="dv-qhero">{heroMap()[q.unlocksHero]}</span>
                      </Show>
                      <Show when={q.minWorldLevel > 0}>
                        <span class="dv-qwl">{fmt('depthBadge', { n: q.minWorldLevel })}</span>
                      </Show>
                      <code class="dv-qid">#{q.id}</code>
                    </button>
                  );
                }}</For>
              </div>
            </div>

            {/* Right column: mode, side-effect toggles, live DAG diff preview, apply */}
            <div class="dv-quests-right">
              <Show when={selectedQuest()} fallback={<div class="dv-quests-empty">{l().pickHint}</div>}>{(q) => (
                <>
                  <div class="dv-qtarget-head">
                    <div>
                      <strong>{q().name}</strong>
                      <code>#{q().id}</code>
                      <span class="dv-qtype" data-type={q().questType}>
                        {q().questType === 1 ? l().typeMain : q().questType === 2 ? l().typeSide : l().typeEw}
                      </span>
                    </div>
                    <small>
                      {l().prereqLabel}
                      {q().prerequisites.length > 0
                        ? q().prerequisites.map((pid) => questById().get(pid)?.name ?? `#${pid}`).join(sep())
                        : l().prereqNone}
                    </small>
                  </div>

                  <div class="dv-qmodes">
                    <span class="dv-qsection">{l().modeTitle}</span>
                    <div class="dv-qmode-group">
                      {(['active', 'before', 'completed'] as const).map((m) => (
                        <button
                          type="button"
                          classList={{ active: mode() === m }}
                          aria-pressed={mode() === m}
                          onClick={() => setMode(m)}
                        >
                          {modeLabel(m)}
                        </button>
                      ))}
                    </div>
                  </div>

                  <div class="dv-qopts">
                    <span class="dv-qsection">{l().optsTitle}</span>
                    <label title={'optCleanItemsTip' in l() ? (l() as { optCleanItemsTip: string }).optCleanItemsTip : l().optCleanItems}>
                      <input class="dv-qcheck" type="checkbox" checked={cleanQuestItems()} onChange={(e) => setCleanQuestItems(e.currentTarget.checked)}/>
                      <span>{l().optCleanItems}</span>
                    </label>
                    <label title={'optResetGatesTip' in l() ? (l() as { optResetGatesTip: string }).optResetGatesTip : l().optResetGates}>
                      <input class="dv-qcheck" type="checkbox" checked={resetQuestGates()} onChange={(e) => setResetQuestGates(e.currentTarget.checked)}/>
                      <span>{l().optResetGates}</span>
                    </label>
                    <label title={'optSyncWlTip' in l() ? (l() as { optSyncWlTip: string }).optSyncWlTip : l().optSyncWl}>
                      <input class="dv-qcheck" type="checkbox" checked={syncWorldLevel()} onChange={(e) => setSyncWorldLevel(e.currentTarget.checked)}/>
                      <span>{l().optSyncWl}</span>
                    </label>
                    <label class="dv-qopt-warn" title={'optRemoveHeroesTip' in l() ? (l() as { optRemoveHeroesTip: string }).optRemoveHeroesTip : l().optRemoveHeroes}>
                      <input class="dv-qcheck" type="checkbox" checked={removeUnreachedHeroes()} onChange={(e) => setRemoveUnreachedHeroes(e.currentTarget.checked)}/>
                      <span>{l().optRemoveHeroes}</span>
                    </label>
                  </div>

                  <div class="dv-qpreview">
                    <div class="dv-qpreview-head">
                      <span>{l().previewTitle}</span>
                      <Show when={previewBusy()}><LoaderCircle size={13} class="animate-spin"/></Show>
                    </div>
                    <Show when={preview()} fallback={<div class="dv-qpreview-msg">{l().previewLoading}</div>}>{(p) => (
                      <div class="dv-qpreview-body">
                        <Show when={!hasDiff()}>
                          <div class="dv-qpreview-msg"><CheckCircle2 size={13}/> {l().noChanges}</div>
                        </Show>

                        <Show when={p().willReset.length > 0}>
                          <div class="dv-qdiff-block" data-kind="reset">
                            <b>{fmt('willResetTitle', { n: p().willReset.length })}</b>
                            <div class="dv-qchips">
                              <For each={p().willReset}>{(item) => <span>{item.name}</span>}</For>
                            </div>
                          </div>
                        </Show>

                        <Show when={p().willClaim.length > 0}>
                          <div class="dv-qdiff-block" data-kind="claim">
                            <b>{fmt('willClaimTitle', { n: p().willClaim.length })}</b>
                            <div class="dv-qchips">
                              <For each={p().willClaim}>{(item) => <span>{item.name}</span>}</For>
                            </div>
                          </div>
                        </Show>

                        <Show when={p().willActivate.length > 0}>
                          <div class="dv-qdiff-block" data-kind="activate">
                            <b>{fmt('willActivateTitle', { n: p().willActivate.length })}</b>
                            <div class="dv-qchips">
                              <For each={p().willActivate}>{(item) => <span>{item.name}</span>}</For>
                            </div>
                          </div>
                        </Show>

                        <div class="dv-qdiff-notes">
                          <b>{l().sideEffectsTitle}</b>
                          <Show when={p().cleanedQuestItems.length > 0}>
                            <div>{fmt('cleanedItems', { list: p().cleanedQuestItems.map((i) => `#${i.itemId}×${i.count}`).join(sep()) })}</div>
                          </Show>
                          <Show when={p().resetGates.length > 0}>
                            <div>{fmt('resetGates', { list: p().resetGates.map((g) => `${g.stage}:${g.iobjCfg}`).join(sep()) })}</div>
                          </Show>
                          <Show when={p().worldLevelAfter !== p().worldLevelBefore}>
                            <div>{fmt('wlChange', { from: p().worldLevelBefore, to: p().worldLevelAfter })}</div>
                          </Show>
                          <Show when={p().heroesAdded.length > 0}>
                            <div>{fmt('heroesAdded', { list: p().heroesAdded.map((h) => heroName(h)).join(sep()) })}</div>
                          </Show>
                          <Show when={p().heroesRemoved.length > 0}>
                            <div class="dv-qnote-warn">{fmt('heroesRemoved', { list: p().heroesRemoved.map((h) => heroName(h)).join(sep()) })}</div>
                          </Show>
                          <Show when={p().autoCompletedSteps.length > 0}>
                            <div class="dv-qnote-warn">{fmt('autoSteps', { list: p().autoCompletedSteps.join(sep()) })}</div>
                          </Show>
                          <Show when={p().loop2ResetIds.length > 0}>
                            <div>{fmt('loop2Cleared', { list: p().loop2ResetIds.map((id) => `#${id}`).join(sep()) })}</div>
                          </Show>
                          <div>{fmt('weeklyKept', { n: p().preservedWeeklyCount })}</div>
                        </div>
                      </div>
                    )}</Show>
                  </div>
                </>
              )}</Show>

              <div class="dv-qactions">
                <button
                  type="button"
                  class="primary-button"
                  disabled={!selectedQuest() || isInRaid() || props.busy || applying() || previewBusy() || !preview()}
                  onClick={() => selectedQuest() && void applyJump(selectedQuest()!.id, mode())}
                >
                  {applying() ? <LoaderCircle size={14} class="animate-spin"/> : <Undo2 size={14}/>}
                  <span>{l().applyBtn}</span>
                </button>
                <button
                  type="button"
                  class="danger-button"
                  disabled={isInRaid() || props.busy || applying()}
                  onClick={() => void applyJump(0, 'reset_all')}
                >
                  <RotateCcw size={13}/>
                  <span>{l().resetAllBtn}</span>
                </button>
              </div>
            </div>
          </div>
        </div>
      </Show>
    </section>
  );
}
