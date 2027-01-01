import { For, Show, createSignal, type JSX } from 'solid-js';
import { invoke } from '@tauri-apps/api/core';
import { Copy, Network, RotateCcw, Save, Shield, Wifi } from 'lucide-solid';
import type { Language } from '../i18n';

export type AddressSettings = { lanHost?: string | null; tailscaleHost?: string | null };
export type Interfaces = { lan: string[]; tailscale: string[] };
type Route = keyof Interfaces;

const copy = {
  zh: {
    title: '玩家连接地址', intro: '同一网络用局域网地址，远程用 Tailscale。两条线路可同时使用。',
    lan: '局域网', vpn: 'Tailscale VPN', save: '保存地址', saved: '地址已保存，下次连接时生效',
    auto: '自动识别', manual: '手动', reset: '恢复自动', missing: '未检测到', offline: '此地址不在本机，当前使用实际接入地址',
    invalidLan: '请输入 192.168、10 或 172.16–31 开头的局域网 IPv4 地址',
    invalidVpn: '请输入 100.64–100.127 开头的 Tailscale IPv4 地址',
    copy: '复制', copied: '已复制地址', failed: '无法复制，请手动复制', empty: '可手动输入 IPv4 地址', more: '其他连接设置',
    fallback: '转发或中继的备用地址，修改后重启本地服生效。'
  },
  en: {
    title: 'Player addresses', intro: 'Use LAN on the same network and Tailscale for remote play. Both work at the same time.',
    lan: 'Local network', vpn: 'Tailscale VPN', save: 'Save addresses', saved: 'Saved for new connections',
    auto: 'Automatic', manual: 'Manual', reset: 'Use automatic', missing: 'Not detected', offline: 'Address unavailable here. Using the incoming interface.',
    invalidLan: 'Enter a private IPv4 address in 192.168, 10 or 172.16–31.',
    invalidVpn: 'Enter a Tailscale IPv4 address in 100.64–100.127.',
    copy: 'Copy', copied: 'Address copied', failed: 'Copy failed. Please copy it manually.', empty: 'Enter an IPv4 address', more: 'Other connection settings',
    fallback: 'Fallback for tunnels or relays. Restart the server after changing it.'
  },
  ja: {
    title: 'プレイヤー接続先', intro: '同じネットワークでは LAN、外出先では Tailscale を使用します。両方から同時に接続できます。',
    lan: 'ローカルネットワーク', vpn: 'Tailscale VPN', save: 'アドレスを保存', saved: '保存しました。次回の接続から有効です',
    auto: '自動検出', manual: '手動', reset: '自動に戻す', missing: '未検出', offline: 'この PC にないため、現在の接続先を使用します。',
    invalidLan: '192.168、10、172.16～31 で始まる IPv4 を入力してください。',
    invalidVpn: '100.64～100.127 で始まる Tailscale IPv4 を入力してください。',
    copy: 'コピー', copied: 'コピーしました', failed: '手動でコピーしてください', empty: 'IPv4 アドレスを入力', more: 'その他の接続設定',
    fallback: '転送や中継用の予備アドレスです。変更後にサーバーを再起動してください。'
  },
  es: {
    title: 'Direcciones de acceso', intro: 'Usa LAN en la misma red y Tailscale a distancia. Las dos conexiones pueden usarse a la vez.',
    lan: 'Red local', vpn: 'Tailscale VPN', save: 'Guardar direcciones', saved: 'Guardado para las próximas conexiones',
    auto: 'Automática', manual: 'Manual', reset: 'Usar automática', missing: 'Sin detectar', offline: 'Dirección ausente en este PC. Se usará la interfaz de entrada.',
    invalidLan: 'Escribe una IPv4 privada de 192.168, 10 o 172.16–31.',
    invalidVpn: 'Escribe una IPv4 de Tailscale de 100.64–100.127.',
    copy: 'Copiar', copied: 'Dirección copiada', failed: 'No se pudo copiar. Copia la dirección manualmente.', empty: 'Escribe una IPv4', more: 'Otras opciones de conexión',
    fallback: 'Dirección alternativa para túneles. Reinicia el servidor tras cambiarla.'
  },
  ko: {
    title: '플레이어 접속 주소', intro: '같은 네트워크에서는 LAN, 외부에서는 Tailscale을 사용하세요. 두 경로로 동시에 접속할 수 있습니다.',
    lan: '로컬 네트워크', vpn: 'Tailscale VPN', save: '주소 저장', saved: '저장했습니다. 다음 연결부터 적용됩니다',
    auto: '자동 감지', manual: '수동', reset: '자동으로 복원', missing: '감지되지 않음', offline: '이 PC에 없는 주소이므로 현재 연결 주소가 적용됩니다.',
    invalidLan: '192.168, 10 또는 172.16–31로 시작하는 IPv4 주소를 입력하세요.',
    invalidVpn: '100.64–100.127로 시작하는 Tailscale IPv4 주소를 입력하세요.',
    copy: '복사', copied: '주소를 복사했습니다', failed: '복사할 수 없습니다. 직접 복사하세요.', empty: 'IPv4 주소 입력', more: '기타 연결 설정',
    fallback: '터널 및 릴레이용 예비 주소입니다. 변경 후 서버를 다시 시작하세요.'
  },
};

export const addressCopy = (language: Language) => copy[language];

function valid(route: Route, value: string) {
  if (!value) return true;
  const parts = value.split('.');
  if (parts.length !== 4 || !parts.every(p => /^(0|[1-9]\d{0,2})$/.test(p) && +p <= 255)) return false;
  const [a,b] = parts.map(Number);
  return route === 'tailscale' ? a === 100 && b >= 64 && b <= 127 :
    a === 10 || (a === 192 && b === 168) || (a === 172 && b >= 16 && b <= 31);
}

export default function PlayerAddresses(props: {
  language: Language; settings?: AddressSettings; interfaces?: Interfaces; busy: boolean;
  notify: (message: string, error?: boolean) => void;
  onSaved: (settings: AddressSettings) => void; children: JSX.Element;
}) {
  const t = () => copy[props.language];
  const routes: Route[] = ['lan','tailscale'];
  // An untouched field follows the latest status. Polling must never replace a draft.
  const [draft, setDraft] = createSignal<Partial<Record<Route,string | null>>>({});
  const [saving, setSaving] = createSignal(false);
  const stored = (key: Route) => (key === 'lan' ? props.settings?.lanHost : props.settings?.tailscaleHost) ?? '';
  const manual = (key: Route) => (draft()[key] === undefined ? stored(key) : draft()[key] ?? '').trim();
  const candidates = (key: Route) => props.interfaces?.[key] ?? [];
  const detected = (key: Route) => candidates(key)[0] ?? '';
  const value = (key: Route) => {
    const state = draft()[key];
    return state === undefined ? (stored(key) || detected(key)) : (state ?? detected(key));
  };
  const dirty = () => routes.some(k => manual(k) !== stored(k));
  const update = (key: Route, value: string | null) => setDraft(old => ({ ...old, [key]: value }));
  const reset = (key: Route) => update(key, null);
  async function save() {
    if (!props.settings || !dirty() || saving() || props.busy || routes.some(k => !valid(k, manual(k)))) return;
    const lanHost = manual('lan'), tailscaleHost = manual('tailscale');
    setSaving(true);
    try {
      await invoke('manager_set_player_addresses', {lanHost, tailscaleHost});
      props.onSaved({lanHost: lanHost || null, tailscaleHost: tailscaleHost || null});
      setDraft({});
      props.notify(t().saved);
    } catch (err) {
      props.notify(String(err),true);
    } finally { setSaving(false); }
  }
  async function copyAddress(key: Route) {
    try { await navigator.clipboard.writeText(value(key).trim()); props.notify(t().copied); }
    catch { props.notify(t().failed,true); }
  }
  return (
    <section class="surface-card p-5" data-player-addresses>
      <div class="flex items-center justify-between gap-4">
        <div>
          <h3 class="card-title flex items-center gap-2"><Network size={16}/>{t().title}</h3>
          <p class="mt-1 text-[12px] text-ice-300">{t().intro}</p>
        </div>
        <button class="primary-button shrink-0" data-save-addresses disabled={!dirty() || props.busy || saving() || routes.some(k=>!valid(k,manual(k)))}
          onClick={() => void save()}><Save size={14}/>{t().save}</button>
      </div>
      <div class="mt-4 grid grid-cols-2 gap-5">
        <For each={routes}>{key => {
          const lan = key === 'lan';
          const label = () => lan ? t().lan : t().vpn;
          const id = 'player-address-' + key;
          const invalid = () => !valid(key, manual(key));
          const unavailable = () => !!manual(key) && !invalid() && !candidates(key).includes(manual(key));
          return (
            <div class="min-w-0">
              <div class="mb-2 flex min-h-6 items-center gap-2">
                <label class="flex items-center gap-2 text-[13px] font-bold" for={id}>
                  <span class="text-aqua-300">{lan ? <Wifi size={15}/> : <Shield size={15}/>}</span>{label()}
                </label>
                <span class="tiny-chip">{manual(key) ? t().manual : detected(key) ? t().auto : t().missing}</span>
                <Show when={manual(key)}>
                  <button class="ml-auto flex items-center gap-1 text-[11px] text-ice-300 hover:text-aqua-300" data-reset={key}
                    disabled={saving()} onClick={() => reset(key)}><RotateCcw size={12}/>{t().reset}</button>
                </Show>
              </div>
              <div class="flex items-center gap-2">
                <input id={id} list={id+'-list'} class="input-field min-w-0 flex-1 font-mono text-[14px] tabular-nums"
                  value={value(key)} autocomplete="off" spellcheck={false} placeholder={t().empty}
                  aria-invalid={invalid()} aria-describedby={id+'-error'} disabled={!props.settings || saving()}
                  onInput={e => update(key, e.currentTarget.value)}
                  onBlur={()=>{if (!manual(key)) reset(key);}}
                  onKeyDown={e=>{if(e.key==='Enter') void save();}}/>
                <datalist id={id+'-list'}><For each={candidates(key)}>{ip=><option value={ip}/>}</For></datalist>
                <button class="quiet-button shrink-0 min-h-[39px]" title={t().copy+' · '+label()} aria-label={t().copy+' '+label()}
                  data-copy={key} disabled={!value(key).trim() || invalid()} onClick={() => void copyAddress(key)}>
                  <Copy size={14}/>{t().copy}
                </button>
              </div>
              <div id={id+'-error'} aria-live="polite" class="text-[11px] leading-4">
                <Show when={invalid()}><p class="mt-1 text-rose-300">{lan ? t().invalidLan : t().invalidVpn}</p></Show>
                <Show when={unavailable()}><p class="mt-1 text-amber-300">{t().offline}</p></Show>
              </div>
            </div>
          );
        }}</For>
      </div>
      {props.children}
    </section>
  );
}
