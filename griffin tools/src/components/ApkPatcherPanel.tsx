import { For, Show, createSignal, onCleanup, onMount } from 'solid-js';
import { invoke } from '@tauri-apps/api/core';
import { listen } from '@tauri-apps/api/event';
import { FileUp, FolderOpen, LoaderCircle, Smartphone, Wrench } from 'lucide-solid';
import type { Language } from '../i18n';

type Progress = { stage: string; pct: number; message: string };

const text = {
  es: {
    title: 'Parchear APK de Android', hint: 'Parchea el APK oficial de GF2 con LSPatch y AnimeGamesProxy, igual que en el teléfono, sin comandos.',
    step1: '1. APK oficial de GF2', choose: 'Elegir APK', none: 'Ningún APK elegido',
    step2: '2. Parchear', patch: 'Parchear', patching: 'Parcheando…', firstTime: 'La primera vez descarga Java, LSPatch y AnimeGamesProxy (~70 MB).',
    step3: '3. Instalar', install: 'Instalar en emulador o teléfono', folder: 'Abrir carpeta',
    installHint: 'Desinstala antes el juego oficial (el parcheado tiene otra firma). Para el teléfono activa la depuración USB, o copia el APK a mano.',
    step4: '4. En el juego', step4Text: 'Toca «Settings», activa el proxy y escribe la dirección del servidor (http://IP:puerto).',
    log: 'Registro', done: 'APK parcheado', installed: 'Instalado',
  },
  en: {
    title: 'Patch Android APK', hint: 'Patches the official GF2 APK with LSPatch and AnimeGamesProxy, like on the phone, without commands.',
    step1: '1. Official GF2 APK', choose: 'Choose APK', none: 'No APK chosen',
    step2: '2. Patch', patch: 'Patch', patching: 'Patching…', firstTime: 'The first time it downloads Java, LSPatch and AnimeGamesProxy (~70 MB).',
    step3: '3. Install', install: 'Install on emulator or phone', folder: 'Open folder',
    installHint: 'Uninstall the official game first (the patched one has another signature). For a phone enable USB debugging, or copy the APK by hand.',
    step4: '4. In the game', step4Text: 'Tap «Settings», enable the proxy and type the server address (http://IP:port).',
    log: 'Log', done: 'APK patched', installed: 'Installed',
  },
  zh: {
    title: '修补安卓 APK', hint: '用 LSPatch 和 AnimeGamesProxy 修补官方 GF2 APK，与手机上相同，无需命令。',
    step1: '1. 官方 GF2 APK', choose: '选择 APK', none: '未选择 APK',
    step2: '2. 修补', patch: '修补', patching: '修补中…', firstTime: '首次使用会下载 Java、LSPatch 和 AnimeGamesProxy（约 70 MB）。',
    step3: '3. 安装', install: '安装到模拟器或手机', folder: '打开目录',
    installHint: '请先卸载官方游戏（修补版签名不同）。手机需开启 USB 调试，或手动复制 APK。',
    step4: '4. 游戏内', step4Text: '点 «Settings»，开启代理并填写服务器地址（http://IP:端口）。',
    log: '日志', done: 'APK 已修补', installed: '已安装',
  },
  ko: {
    title: 'Android APK 패치',
    hint: '휴대폰에서처럼 LSPatch와 AnimeGamesProxy로 공식 GF2 APK를 패치합니다. 명령어가 필요 없습니다.',
    step1: '1. 공식 GF2 APK',
    choose: 'APK 선택',
    none: '선택한 APK 없음',
    step2: '2. 패치',
    patch: '패치 실행',
    patching: '패치 중…',
    firstTime: '처음 실행할 때 Java, LSPatch, AnimeGamesProxy를 다운로드합니다(약 70MB).',
    step3: '3. 설치',
    install: '에뮬레이터 또는 휴대폰에 설치',
    folder: '폴더 열기',
    installHint: '서명이 다르므로 공식 게임을 먼저 제거하세요. 휴대폰은 USB 디버깅을 켜거나 APK를 직접 복사하세요.',
    step4: '4. 게임에서 설정',
    step4Text: '설정에서 프록시를 켜고 서버 주소(http://IP:포트)를 입력하세요.',
    log: '로그',
    done: 'APK 패치 완료',
    installed: '설치 완료',
  },
  ja: {
    title: 'Android APK をパッチ', hint: '公式 GF2 APK を LSPatch と AnimeGamesProxy でパッチします（スマホと同じ、コマンド不要）。',
    step1: '1. 公式 GF2 APK', choose: 'APK を選択', none: 'APK が未選択です',
    step2: '2. パッチ', patch: 'パッチ', patching: 'パッチ中…', firstTime: '初回は Java、LSPatch、AnimeGamesProxy（約 70 MB）をダウンロードします。',
    step3: '3. インストール', install: 'エミュレーター／スマホにインストール', folder: 'フォルダを開く',
    installHint: '先に公式ゲームをアンインストールしてください（署名が異なります）。スマホは USB デバッグを有効にするか、APK を手動でコピーしてください。',
    step4: '4. ゲーム内', step4Text: '«Settings» をタップし、プロキシを有効にしてサーバーアドレス（http://IP:ポート）を入力します。',
    log: 'ログ', done: 'APK をパッチしました', installed: 'インストールしました',
  },
};

export default function ApkPatcherPanel(props: { language: Language; notify: (m: string, error?: boolean) => void }) {
  const t = (k: keyof typeof text.es) => text[props.language][k];
  const [apk, setApk] = createSignal('');
  const [patched, setPatched] = createSignal('');
  const [busy, setBusy] = createSignal(false);
  const [lines, setLines] = createSignal<string[]>([]);
  const [prog, setProg] = createSignal<Progress>();
  const add = (line: string) => setLines((all) => [...all.slice(-400), line]);

  onMount(async () => {
    const offLog = await listen<string>('apk-patcher-log', (e) => add(e.payload));
    const offProg = await listen<Progress>('manager-progress', (e) => { if (busy()) setProg(e.payload); });
    onCleanup(() => { offLog(); offProg(); });
  });

  const pick = async () => {
    const path = await invoke<string | null>('apk_patcher_pick');
    if (path) { setApk(path); setPatched(''); }
  };

  const run = async (work: () => Promise<void>) => {
    setBusy(true); setProg(undefined);
    try { await work(); } catch (err) { add(`ERROR: ${err}`); props.notify(String(err), true); } finally { setBusy(false); setProg(undefined); }
  };

  const patch = () => run(async () => { const out = await invoke<string>('apk_patcher_patch', { apk: apk() }); setPatched(out); props.notify(t('done')); });
  const install = () => run(async () => { await invoke('apk_patcher_install', { apk: patched() }); props.notify(t('installed')); });

  return <div>
    <div class="mb-5"><h2 class="section-title">{t('title')}</h2><p class="section-subtitle">{t('hint')}</p></div>
    <div class="grid grid-cols-[1fr_1fr] gap-4">
      <section class="surface-card p-5">
        <h3 class="card-title">{t('step1')}</h3>
        <div class="mt-3 flex items-center gap-3"><button class="quiet-button" disabled={busy()} onClick={() => void pick()}><FileUp size={14}/> {t('choose')}</button><span class="min-w-0 truncate text-[12px] text-ice-300" title={apk()}>{apk() || t('none')}</span></div>
        <h3 class="card-title mt-6">{t('step2')}</h3>
        <p class="card-caption">{t('firstTime')}</p>
        <button class="primary-button mt-3" disabled={busy() || !apk()} onClick={() => void patch()}><Show when={busy()} fallback={<Wrench size={15}/>}><LoaderCircle size={15} class="animate-spin"/></Show> {busy() ? t('patching') : t('patch')}</button>
        <Show when={prog()}>{(p) => <div class="mt-3"><div class="h-1.5 overflow-hidden rounded bg-white/[0.06]"><div class="h-full bg-aqua-400" style={{ width: `${Math.min(100, p().pct)}%` }}/></div><div class="mt-1 text-[11px] text-ice-500">{p().message}</div></div>}</Show>
        <h3 class="card-title mt-6">{t('step3')}</h3>
        <p class="card-caption">{t('installHint')}</p>
        <div class="mt-3 flex gap-2"><button class="primary-button" disabled={busy() || !patched()} onClick={() => void install()}><Smartphone size={15}/> {t('install')}</button><button class="quiet-button" disabled={!patched()} onClick={() => void invoke('apk_patcher_reveal', { path: patched() })}><FolderOpen size={14}/> {t('folder')}</button></div>
        <h3 class="card-title mt-6">{t('step4')}</h3>
        <p class="card-caption">{t('step4Text')}</p>
      </section>
      <section class="surface-card p-5"><h3 class="card-title">{t('log')}</h3><pre class="command-output mt-3 max-h-[520px] overflow-auto whitespace-pre-wrap"><For each={lines()}>{(l) => <div>{l}</div>}</For></pre></section>
    </div>
  </div>;
}
