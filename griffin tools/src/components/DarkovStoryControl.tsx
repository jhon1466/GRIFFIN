import { invoke } from '@tauri-apps/api/core';
import { createEffect, createMemo, createSignal, on, onCleanup } from 'solid-js';
import { Activity, Crosshair, EyeOff, Feather, RefreshCw, Shield, Zap } from 'lucide-solid';
import type { Language } from '../i18n';

const icons = [Shield, EyeOff, Zap, Crosshair, Activity, Feather] as const;
type Flag = 1 | 2 | 4 | 8 | 16 | 32;
type Props = {
  language: Language;
  local: boolean;
  connected: boolean;
  target: string;
  loadedUid?: number;
};

const labels = {
  zh: {
    title: '剧情测试', names: ["免伤","隐身","速杀","免换弹","无限体力","无负重"],
    tips: ["免疫角色受到的伤害，怪物仍可发现你","降低声音并禁止产生仇恨，不免疫伤害","主动命中可受伤的敌人时触发","按实际容量锁定满弹匣，关掉后恢复真实余弹","奔跑、翻滚时电量保持满值","取消负重减速，保留物品和负重天赋"],
    link: '请先关联目标账号并加载存档', offline: '请先连接本地服', remote: '仅支持本地服',
    ready: '局内可切换 · 跨局保留',
    refresh: '刷新开关状态', busy: '同步中…', error: '同步失败，请刷新重试',
  },
  en: {
    title: 'Story test', names: ["Immune","Stealth","One hit","Full mag","Stamina","Light load"],
    tips: ["Negate incoming damage","Suppress detection and noise","KO on a direct hit","Keep each magazine full","Keep stamina full","Ignore weight slowdown"],
    link: 'Load the target account first', offline: 'Connect to the local server', remote: 'Local server only',
    ready: 'Live · Saved across raids',
    refresh: 'Refresh switches', busy: 'Syncing…', error: 'Sync failed. Refresh to retry.',
  },
  es: {
    title: 'Prueba de historia', names: ["Inmune","Sigilo","KO","Munición","Energía","Sin peso"],
    tips: ["Evitar daño","Evitar detección","Derribar al acertar","Cargador lleno","Resistencia infinita","Sin penalización de peso"],
    link: 'Carga la cuenta de destino', offline: 'Conecta al servidor local', remote: 'Solo para el servidor local',
    ready: 'En vivo · Se guarda entre partidas',
    refresh: 'Actualizar estado', busy: 'Sincronizando…', error: 'Error. Vuelve a actualizar.',
  },
  ja: {
    title: 'ストーリーテスト', names: ["無敵","隠密","一撃","弾倉固定","体力無限","重量無視"],
    tips: ["ダメージ無効","探知を防ぐ","命中で即撃破","弾倉を満タンに固定","走行中も消耗しない","重量による減速なし"],
    link: '対象アカウントを読み込んでください', offline: 'ローカルサーバーに接続してください', remote: 'ローカルサーバー専用',
    ready: '戦闘中に切替可能・設定保持',
    refresh: '状態を更新', busy: '同期中…', error: '同期に失敗しました。再試行してください。',
  },
  ko: {
    title: '스토리 테스트', names: ["무적","은신","즉시 처치","탄창 고정","무한 체력","무게 무시"],
    tips: ["피해 무효","발각 방지","명중 시 처치","탄창을 가득 유지","달리기 중 소모 없음","과적 감속 무효"],
    link: '대상 계정을 먼저 불러오세요', offline: '로컬 서버에 연결하세요', remote: '로컬 서버 전용',
    ready: '전투 중 변경 가능 · 설정 유지',
    refresh: '상태 새로 고침', busy: '동기화 중…', error: '동기화 실패. 새로 고침하세요.',
  },
};

export default function DarkovStoryControl(props: Props) {
  const l = () => labels[props.language];
  // An editable UID is never sufficient. Both GM entry points must have
  // a matching server response for the account currently shown in the panel.
  const linked = createMemo(() => {
    const id = props.loadedUid;
    return props.local && props.connected && id && Number.isInteger(id) && id > 0 && id <= 0xffffffff
      && String(id) === props.target.trim() ? id : undefined;
  });
  const [saved, setSaved] = createSignal<{ uid: number; mode: number }>();
  const [busy, setBusy] = createSignal(false);
  const [failed, setFailed] = createSignal(false);
  const mode = () => {
    const state = saved();
    return state && state.uid === linked() ? state.mode : undefined;
  };
  let revision = 0;
  async function sync(flag?: Flag) {
    const uid = linked();
    if (!uid || busy() || (flag !== undefined && mode() === undefined)) return;
    const request = ++revision;
    // A focus refresh should not swallow the click that brought GM to the foreground.
    if (flag !== undefined || mode() === undefined) setBusy(true);
    setFailed(false);
    try {
      const enabled = flag === undefined ? null : ((mode() ?? 0) & flag) === 0;
      const actual = await invoke<number>('darkov_story', { uid, flag: flag ?? null, enabled });
      if (request !== revision || linked() !== uid) return;
      if (!Number.isInteger(actual) || actual < 0 || actual > 63) throw Error('Unexpected story mode');
      setSaved({ uid, mode: actual });
    } catch {
      if (request !== revision || linked() !== uid) return;
      setSaved(undefined);
      setFailed(true);
    } finally {
      if (request === revision) setBusy(false);
    }
  }
  createEffect(on(linked, (uid) => {
    ++revision;
    setSaved(undefined);
    setBusy(false);
    setFailed(false);
    if (uid) void sync();
  }));
  const refresh = () => { void sync(); };
  window.addEventListener('focus', refresh);
  onCleanup(() => { ++revision; window.removeEventListener('focus', refresh); });

  const status = () => {
    if (!props.local) return l().remote;
    if (!props.connected) return l().offline;
    if (!linked()) return l().link;
    if (failed()) return l().error;
    if (busy() || mode() === undefined) return l().busy;
    return l().ready;
  };
  return (
    <section class="surface-card dv-story" aria-label={l().title} aria-busy={busy()}>
      <div class="dv-story-details">
        <h3 class="dv-heading">{l().title}<code>{linked() ? 'UID ' + linked() : ''}</code></h3>
        <p aria-live="polite" classList={{ 'dv-story-error': failed() }}>{status()}</p>
        <button class="dv-story-refresh" type="button" aria-label={l().refresh} title={l().refresh}
          disabled={!linked() || busy()} onClick={refresh}>
          <RefreshCw size={15} classList={{ 'animate-spin': busy() }}/>
        </button>
      </div>
      <div class="dv-story-switches">
        {icons.map((Icon, index) => {
          const flag = (1 << index) as Flag;
          return (
            <button type="button" class="dv-story-toggle" role="switch"
              aria-checked={((mode() ?? 0) & flag) !== 0}
              disabled={!linked() || mode() === undefined || busy()}
              title={l().tips[index]} onClick={() => void sync(flag)}>
              <Icon size={15} aria-hidden="true"/>
              <span>{l().names[index]}</span>
              <span class="dv-story-track" aria-hidden="true"/>
            </button>
          );
        })}
      </div>
    </section>
  );
}
