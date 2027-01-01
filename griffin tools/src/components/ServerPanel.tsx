import { Show, createSignal, onCleanup, onMount } from 'solid-js';
import { invoke } from '@tauri-apps/api/core';
import { listen } from '@tauri-apps/api/event';
import {
  ArrowDownToLine, Copy, FolderOpen, Gamepad2, LoaderCircle, Play, RefreshCw, Server, Square,
} from 'lucide-solid';
import type { Language } from '../i18n';
import PlayerAddresses, { addressCopy, type AddressSettings, type Interfaces } from './PlayerAddresses';

type Settings = AddressSettings & { serverVersion?: string; patcherVersion?: string; gameDir?: string; autoUpdate: boolean; publicHost: string };
type Status = {
  appVersion: string; settings: Settings; playerAddresses: Interfaces; installed: boolean; serverRunning: boolean; postgresRunning: boolean;
  busyPorts: number[]; dataDir: string; patcherInGame: boolean;
};
type Progress = { stage: string; pct: number; message: string };

const text = {
  es: {
    title: 'Servidor local', hint: 'Instala, inicia y mantiene actualizado Griffin sin compilar nada.',
    running: 'Encendido', stopped: 'Apagado', notInstalled: 'No instalado', install: 'Instalar todo', update: 'Buscar actualizaciones',
    start: 'Iniciar servidor', stop: 'Detener', version: 'Versión del servidor', app: 'Versión de GM Tools', db: 'Base de datos',
    auto: 'Instalar actualizaciones automáticamente',
    save: 'Guardar',
    game: 'Juego', gameDir: 'Carpeta de GF2 (donde está GF2_Exilium.exe)', patch: 'Instalar parche', play: 'Jugar',
    patched: 'Parche instalado', unpatched: 'Parche no instalado', log: 'Registro del servidor', folder: 'Abrir carpeta',
    diag: 'Copiar diagnóstico', copied: 'Diagnóstico copiado', ports: 'Puertos ocupados por otro programa:', saved: 'Guardado',
  },
  en: {
    title: 'Local server', hint: 'Installs, starts and keeps Griffin up to date without building anything.',
    running: 'Running', stopped: 'Stopped', notInstalled: 'Not installed', install: 'Install everything', update: 'Check for updates',
    start: 'Start server', stop: 'Stop', version: 'Server version', app: 'GM Tools version', db: 'Database',
    auto: 'Install updates automatically',
    save: 'Save',
    game: 'Game', gameDir: 'GF2 folder (where GF2_Exilium.exe is)', patch: 'Install patch', play: 'Play',
    patched: 'Patch installed', unpatched: 'Patch not installed', log: 'Server log', folder: 'Open folder',
    diag: 'Copy diagnostics', copied: 'Diagnostics copied', ports: 'Ports used by another program:', saved: 'Saved',
  },
  zh: {
    title: '本地服务器', hint: '无需编译即可安装、启动并自动更新 Griffin。',
    running: '运行中', stopped: '已停止', notInstalled: '未安装', install: '一键安装', update: '检查更新',
    start: '启动服务器', stop: '停止', version: '服务器版本', app: 'GM Tools 版本', db: '数据库',
    auto: '自动安装更新', save: '保存',
    game: '游戏', gameDir: 'GF2 目录（包含 GF2_Exilium.exe）', patch: '安装补丁', play: '开始游戏',
    patched: '补丁已安装', unpatched: '补丁未安装', log: '服务器日志', folder: '打开目录',
    diag: '复制诊断信息', copied: '已复制', ports: '端口被其他程序占用：', saved: '已保存',
  },
  ko: {
    title: '로컬 서버',
    hint: '직접 빌드하지 않고 Griffin을 설치, 실행하고 최신 버전으로 유지합니다.',
    running: '실행 중',
    stopped: '중지됨',
    notInstalled: '설치 안 됨',
    install: '모두 설치',
    update: '업데이트 확인',
    start: '서버 시작',
    stop: '중지',
    version: '서버 버전',
    app: 'GM Tools 버전',
    db: '데이터베이스',
    auto: '업데이트 자동 설치',
    save: '저장',
    game: '게임',
    gameDir: 'GF2 폴더(GF2_Exilium.exe 위치)',
    patch: '패치 설치',
    play: '게임 시작',
    patched: '패치 설치됨',
    unpatched: '패치 미설치',
    log: '서버 로그',
    folder: '폴더 열기',
    diag: '진단 정보 복사',
    copied: '진단 정보 복사 완료',
    ports: '다른 프로그램이 사용 중인 포트',
    saved: '저장 완료',
  },
  ja: {
    title: 'ローカルサーバー', hint: 'ビルド不要でGriffinをインストール・起動し、最新の状態に保ちます。',
    running: '稼働中', stopped: '停止中', notInstalled: '未インストール', install: 'すべてインストール', update: '更新を確認',
    start: 'サーバー起動', stop: '停止', version: 'サーバーのバージョン', app: 'GM Toolsのバージョン', db: 'データベース',
    auto: '更新を自動でインストール',
    save: '保存',
    game: 'ゲーム', gameDir: 'GF2フォルダ（GF2_Exilium.exe がある場所）', patch: 'パッチをインストール', play: 'プレイ',
    patched: 'パッチ適用済み', unpatched: 'パッチ未適用', log: 'サーバーログ', folder: 'フォルダを開く',
    diag: '診断情報をコピー', copied: '診断情報をコピーしました', ports: '他のプログラムが使用中のポート：', saved: '保存しました',
  },
};

export default function ServerPanel(props: { language: Language; onVersion: (version: string) => void; onStarted: () => void; notify: (m: string, error?: boolean) => void }) {
  const t = (k: keyof typeof text.es) => text[props.language][k];
  const [status, setStatus] = createSignal<Status>();
  const [prog, setProg] = createSignal<Progress>();
  const [working, setWorking] = createSignal(false);
  const [log, setLog] = createSignal('');
  const [host, setHost] = createSignal('');
  const networkText = () => addressCopy(props.language);
  let revision = 0;
  function savedAddresses(values: AddressSettings) {
    // Invalidate a status request that started before the settings were written.
    revision++;
    setStatus(old => old && ({...old, settings: {...old.settings, ...values}}));
  }
  /** The remote Griffin the GM Tools last connected to (the Pixel behind the VPS): with the local server off, "Play" plays there. */
  const remoteServer = (): string | null => {
    const saved = typeof localStorage === 'undefined' ? null : localStorage.getItem('gm.address');
    return saved && !/^https:\/\/(127\.0\.0\.1|\[::1\]|localhost)(:\d+)?\/?$/i.test(saved.trim()) ? saved.trim() : null;
  };
  const [gameDir, setGameDir] = createSignal('');
  let timer: number | undefined;
  let unlisten: (() => void) | undefined;

  async function refresh() {
    const id = ++revision;
    const s = await invoke<Status>('manager_status');
    if (id !== revision) return;
    if (!status()) setHost(s.settings.publicHost);
    setStatus(s);
    props.onVersion(s.appVersion);
    if (!gameDir() && s.settings.gameDir) setGameDir(s.settings.gameDir);
    setLog(await invoke<string>('manager_log_tail', { lines: 120 }));
  }

  async function run(action: () => Promise<unknown>, ok?: string) {
    setWorking(true);
    try {
      const r = await action();
      if (typeof r === 'string') props.notify(r);
      else if (ok) props.notify(ok);
    } catch (e) { props.notify(String(e), true); }
    finally { setWorking(false); void refresh(); }
  }

  const start = () => run(async () => {
    await invoke('manager_start');
    // Give Griffin a moment to open its ports, then connect GM Tools with the generated token.
    window.setTimeout(props.onStarted, 4000);
  }, t('running'));

  function copyDiag() {
    const s = status();
    const lines = [
      `GM Tools ${s?.appVersion} · server ${s?.settings.serverVersion ?? '-'} · patcher ${s?.settings.patcherVersion ?? '-'}`,
      `running=${s?.serverRunning} postgres=${s?.postgresRunning} busyPorts=${s?.busyPorts.join(',') || '-'}`,
      `host=${s?.settings.publicHost} gameDir=${s?.settings.gameDir ?? '-'} patched=${s?.patcherInGame}`,
      `data=${s?.dataDir}`, `last=${prog()?.message ?? '-'}`, '', log().split('\n').slice(-60).join('\n'),
    ];
    void navigator.clipboard.writeText(lines.join('\n')).then(() => props.notify(t('copied')));
  }

  onMount(() => {
    void refresh();
    timer = window.setInterval(() => void refresh(), 3000);
    void listen<Progress>('manager-progress', (ev) => {
      setProg(ev.payload);
      if (ev.payload.stage === 'done' || ev.payload.stage === 'error') void refresh();
    }).then((u) => (unlisten = u));
  });
  onCleanup(() => { if (timer) window.clearInterval(timer); unlisten?.(); });

  const badge = () => (status()?.serverRunning ? t('running') : status()?.installed ? t('stopped') : t('notInstalled'));

  return (
    <div class="flex flex-col gap-4">
      <div class="flex items-end justify-between">
        <div><h2 class="section-title">{t('title')}</h2><p class="section-subtitle">{t('hint')}</p></div>
        <span class={`tiny-chip ${status()?.serverRunning ? 'text-aqua-300' : ''}`}><Server size={12}/> {badge()}</span>
      </div>

      <section class="surface-card p-5">
        <div class="grid grid-cols-4 gap-4 text-[12px]">
          <div><div class="card-caption">{t('version')}</div><div class="mt-1 text-[15px] font-bold">{status()?.settings.serverVersion ?? '—'}</div></div>
          <div><div class="card-caption">{t('app')}</div><div class="mt-1 text-[15px] font-bold">{status()?.appVersion ?? '—'}</div></div>
          <div><div class="card-caption">{t('db')}</div><div class="mt-1 text-[15px] font-bold">{status()?.postgresRunning ? t('running') : t('stopped')}</div></div>
          <div class="flex items-start justify-end gap-2">
            <Show when={status()?.serverRunning} fallback={
              <button class="primary-button" disabled={working()} onClick={() => void start()}>
                <Play size={14}/> {status()?.installed ? t('start') : t('install')}
              </button>}>
              <button class="danger-button" disabled={working()} onClick={() => void run(() => invoke('manager_stop'), t('stopped'))}><Square size={14}/> {t('stop')}</button>
            </Show>
            <button class="quiet-button" disabled={working()} onClick={() => void run(() => invoke<string>('manager_update'))}><RefreshCw size={14}/> {t('update')}</button>
          </div>
        </div>
        <Show when={prog()}>
          <div class="mt-4">
            <div class="flex items-center gap-2 text-[12px]"><Show when={working() || (prog()!.stage !== 'done' && prog()!.stage !== 'error')}><LoaderCircle size={13} class="animate-spin"/></Show>
              <span class={prog()!.stage === 'error' ? 'text-red-300' : 'text-ice-300'}>{prog()!.message}</span></div>
            <div class="mt-2 h-1.5 overflow-hidden rounded bg-white/[0.06]"><div class="h-full bg-aqua-400 transition-all" style={{ width: `${Math.min(100, prog()!.pct)}%` }}/></div>
          </div>
        </Show>
        <Show when={(status()?.busyPorts.length ?? 0) > 0}>
          <div class="mt-3 text-[12px] text-amber-300">{t('ports')} {status()!.busyPorts.join(', ')}</div>
        </Show>
      </section>

      <PlayerAddresses language={props.language} settings={status()?.settings} interfaces={status()?.playerAddresses}
        busy={working()} notify={props.notify} onSaved={savedAddresses}>
        <div class="mt-4 flex flex-wrap items-start justify-between gap-3 border-t border-white/10 pt-3 text-[12px]">
          <details class="min-w-0 flex-1">
            <summary class="cursor-pointer text-ice-300 hover:text-aqua-300">{networkText().more}</summary>
            <p class="mb-2 mt-2 text-[11px] text-ice-300">{networkText().fallback}</p>
            <div class="flex max-w-lg gap-2">
              <input class="input-field min-w-0 flex-1" aria-label={networkText().fallback} value={host()} onInput={e => setHost(e.currentTarget.value)}/>
              <button class="secondary-button" disabled={working() || !status()} onClick={() => void run(async () => {
                await invoke('manager_set_settings', { autoUpdate: status()!.settings.autoUpdate, publicHost: host() });
                setHost(host().trim() || '127.0.0.1');
              }, t('saved'))}>{t('save')}</button>
            </div>
          </details>
          <label class="flex items-center gap-2">
            <input type="checkbox" checked={status()?.settings.autoUpdate ?? true} disabled={working() || !status()}
              onChange={e => {
                const autoUpdate = e.currentTarget.checked;
                void run(() => invoke('manager_set_settings', { autoUpdate, publicHost: status()!.settings.publicHost }), t('saved'));
              }}/>
            {t('auto')}
          </label>
        </div>
      </PlayerAddresses>

      <section class="surface-card p-5">
        <h3 class="card-title flex items-center gap-2"><Gamepad2 size={15}/> {t('game')}
          <span class="tiny-chip ml-auto">{status()?.patcherInGame ? t('patched') : t('unpatched')}</span></h3>
        <p class="card-caption mb-3">{t('gameDir')}</p>
        <div class="mt-3 flex gap-2">
          <input class="input-field min-w-0 flex-1" placeholder="C:\Program Files\GF2Exilium\GF2 Game" value={gameDir()} onInput={(e) => setGameDir(e.currentTarget.value)}/>
          <button class="secondary-button" disabled={working()} onClick={() => void run(() => invoke('manager_set_game_dir', { gameDir: gameDir() }), t('patched'))}><ArrowDownToLine size={14}/> {t('patch')}</button>
          <button class="primary-button" disabled={!status()?.patcherInGame || (!status()?.serverRunning && !remoteServer())} onClick={() => void run(() => invoke('manager_play', { remote: status()?.serverRunning ? null : remoteServer() }))}><Play size={14}/> {status()?.serverRunning || !remoteServer() ? t('play') : `${t('play')} · ${remoteServer()!.replace(/^https:\/\//, '')}`}</button>
        </div>
      </section>

      <section class="surface-card p-5">
        <div class="mb-3 flex items-center justify-between">
          <h3 class="card-title">{t('log')}</h3>
          <div class="flex gap-2">
            <button class="quiet-button" onClick={() => void invoke('manager_open_folder')}><FolderOpen size={14}/> {t('folder')}</button>
            <button class="quiet-button" onClick={copyDiag}><Copy size={14}/> {t('diag')}</button>
          </div>
        </div>
        <pre class="max-h-[260px] overflow-auto rounded-lg bg-black/30 p-3 text-[11px] leading-relaxed text-ice-300">{log() || '—'}</pre>
      </section>
    </div>
  );
}
