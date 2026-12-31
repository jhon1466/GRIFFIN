import { For, Show, createMemo, createSignal, onCleanup, onMount } from 'solid-js';
import { ArrowDownToLine, Check, ChevronDown, ChevronUp, GripVertical, MousePointer2Off, Package, Pencil, RefreshCw, Search, Wrench, X } from 'lucide-solid';
import { nativeWindow, openChannel, type ClientRequest, type ContainerKey, type InventoryRow, type Reply, type Snapshot } from './inventorySession';
import '../styles/inventory-window.css';

const copy = {
  zh: {
    title: '危区库存', saved: '已保存', changed: '库存有变化或未能保存，请刷新后重试', busy: '主窗口正在操作', error: '刷新失败，数据可能已过期',
    close: '关闭', fold: '折叠 / 展开', edit: '编辑', pass: '鼠标穿透，两次按快捷键恢复', refresh: '刷新', auto: '自动刷新', opacity: '背景透明度',
    empty: '当前容器没有匹配的道具', search: '名称、编号或格号', raid: '战斗中 · 仅读取已保存库存', key: '隐藏 / 显示', noKey: '可从主窗口恢复', repair: '满修', apply: '保存数量',
  },
  en: {
    title: 'Inventory', saved: 'Saved', changed: 'Inventory changed or save failed. Refresh and retry.', busy: 'Main window busy', error: 'Refresh failed. Data may be stale.',
    close: 'Close', fold: 'Collapse / expand', edit: 'Edit', pass: 'Click through. Press the shortcut twice to restore.', refresh: 'Refresh', auto: 'Auto refresh', opacity: 'Background opacity',
    empty: 'No matching items', search: 'Name, ID or slot', raid: 'In raid · Saved inventory only', key: 'Hide / show', noKey: 'Restore from main window', repair: 'Repair', apply: 'Save count',
  },
  es: {
    title: 'Inventario', saved: 'Guardado', changed: 'El inventario cambió o no se pudo guardar. Actualiza e inténtalo de nuevo.', busy: 'Ventana principal ocupada', error: 'Error al actualizar. Los datos pueden estar desactualizados.',
    close: 'Cerrar', fold: 'Contraer / expandir', edit: 'Editar', pass: 'Permitir clics a través de la ventana. Pulsa el atajo dos veces para recuperar el control.', refresh: 'Actualizar', auto: 'Actualizar', opacity: 'Opacidad del fondo',
    empty: 'Sin resultados', search: 'Nombre, ID o n.º de espacio', raid: 'En combate · Solo datos guardados', key: 'Ver / ocultar', noKey: 'Restaurar desde la ventana principal', repair: 'Reparar', apply: 'Guardar cantidad',
  },
  ko: {
    title: '보관함',
    saved: '저장 완료',
    changed: '보관함이 변경되었거나 저장에 실패했습니다. 새로고침 후 다시 시도하세요.',
    busy: '메인 창 작업 중',
    error: '새로고침 실패. 최신 정보가 아닐 수 있습니다.',
    close: '닫기',
    fold: '접기 / 펼치기',
    edit: '편집',
    pass: '클릭 통과. 단축키를 두 번 누르면 복원됩니다.',
    refresh: '새로고침',
    auto: '자동 새로고침',
    opacity: '배경 불투명도',
    empty: '일치하는 아이템이 없습니다',
    search: '이름, ID 또는 슬롯',
    raid: '탐사 중 · 저장된 보관함만 표시',
    key: '숨기기 / 표시',
    noKey: '메인 창에서 복원',
    repair: '수리',
    apply: '수량 저장',
  },
  ja: {
    title: '危区在庫', saved: '保存済み', changed: '在庫が変更されたか、保存できませんでした。更新してください', busy: 'メイン画面が処理中です', error: '更新失敗。古い情報の可能性があります',
    close: '閉じる', fold: '折りたたみ / 展開', edit: '編集', pass: 'クリック透過。ショートカットを2回押すと解除', refresh: '更新', auto: '自動更新', opacity: '背景の不透明度',
    empty: '該当するアイテムはありません', search: '名前・ID・枠', raid: '戦闘中 · 保存済みの在庫のみ', key: '表示切替', noKey: 'メイン画面から復元', repair: '修理', apply: '数量を保存',
  },
};

export default function FloatingInventory() {
  const [snapshot, setSnapshot] = createSignal<Snapshot>();
  const [active, setActive] = createSignal<ContainerKey>('stash');
  const [query, setQuery] = createSignal('');
  const [edit, setEdit] = createSignal<InventoryRow>();
  const [count, setCount] = createSignal('');
  const [auto, setAuto] = createSignal(true);
  const [pending, setPending] = createSignal(false);
  const [status, setStatus] = createSignal<Exclude<Reply['type'], 'snapshot'>>();
  const [shortcut, setShortcut] = createSignal(false);
  const [passing, setPassing] = createSignal(false);
  const [compact, setCompact] = createSignal(false);
  const [opacity, setOpacity] = createSignal(94);
  const t = () => copy[snapshot()?.language ?? 'zh'];
  const channel = openChannel(window.name);
  let list!: HTMLDivElement;
  const current = () => snapshot()?.tabs.find(tab => tab.key === active());
  const rows = createMemo(() => {
    const q = query().trim().toLowerCase().replace(/^#/, '');
    return (current()?.rows ?? []).filter(row =>
      !q || row.name.toLowerCase().includes(q) || String(row.cfg).includes(q) || String(row.slot) === q);
  });
  let timeout: number;
  let height = window.innerHeight;

  function request(data: ClientRequest) {
    if (pending()) return;
    setPending(true);
    setStatus(undefined);
    channel.postMessage(data);
    timeout = window.setTimeout(() => {
      setPending(false);
      setStatus('error');
    }, 15000);
  }
  const refresh = () => request({ type: 'refresh' });
  const restore = () => { setPassing(false); if (!edit()) refresh(); };
  onMount(() => {
    channel.onmessage = ({ data }: MessageEvent<Reply>) => {
      if (data.type !== 'snapshot' || !data.relabel) {
        window.clearTimeout(timeout);
        setPending(false);
      }
      if (data.type === 'snapshot') {
        const scrollTop = list?.scrollTop ?? 0;
        if (!snapshot()) setActive(data.data.active);
        const editing = edit();
        setSnapshot(data.data);
        setEdit(data.relabel && editing ? current()?.rows.find(row => row.uid === editing.uid && row.slot === editing.slot) : undefined);
        if (!data.relabel) setStatus(undefined);
        document.documentElement.lang = data.data.language;
        if (list) list.scrollTop = scrollTop;
      } else {
        setStatus(data.type);
        if (data.type === 'saved' || data.type === 'changed') setEdit(undefined);
      }
    };
    window.addEventListener('inventory-restore', restore);
    void nativeWindow('shortcut').then(setShortcut).catch(() => setShortcut(false));
    request({ type: 'ready' });
    const timer = window.setInterval(() => {
      if (auto() && !compact() && !edit() && !document.hidden) refresh();
    }, 5000);
    onCleanup(() => {
      window.clearInterval(timer);
      window.clearTimeout(timeout);
      window.removeEventListener('inventory-restore', restore);
      channel.close();
    });
  });

  async function fold() {
    if (!compact()) height = window.innerHeight;
    await nativeWindow('resize', { height: compact() ? height : 48 });
    setCompact(!compact());
  }
  function submit(row: InventoryRow) {
    request({ type: row.durMax ? 'repair' : 'count', account: snapshot()!.uid, container: active(), row, count: Number(count()) });
  }

  return (
    <main class="iv" data-tech={snapshot()?.tech} style={{ '--iv-alpha': opacity() + '%' }}>
      <header>
        <div class="iv-grip" onMouseDown={e => { if (e.button === 0) void nativeWindow('drag'); }}>
          <GripVertical size={17}/><strong>{t().title}</strong><span>#{snapshot()?.uid}</span>
        </div>
        <Show when={shortcut()}>
          <button title={t().pass} aria-pressed={passing()} disabled={!!edit()}
            onClick={() => void nativeWindow('pass').then(() => setPassing(true)).catch(() => setStatus('error'))}><MousePointer2Off/></button>
        </Show>
        <button title={t().fold} onClick={fold}><Show when={compact()} fallback={<ChevronUp/>}><ChevronDown/></Show></button>
        <button title={t().close} onClick={() => void nativeWindow('close')}><X/></button>
      </header>
      <Show when={!compact()}>
        <nav>
          <For each={snapshot()?.tabs}>{tab => (
            <button aria-pressed={active() === tab.key} onClick={() => { setActive(tab.key); setEdit(undefined); setQuery(''); list.scrollTop = 0; }}>
              {tab.name}<b>{tab.rows.length}</b>
            </button>
          )}</For>
        </nav>
        <div class="iv-tools">
          <label><Search/><input type="search" aria-label={t().search} placeholder={t().search} value={query()}
            onInput={e => { setEdit(undefined); setQuery(e.currentTarget.value); }}/></label>
          <label><input type="checkbox" checked={auto()} onChange={e => setAuto(e.currentTarget.checked)}/>{t().auto} 5s</label>
          <button title={t().refresh} disabled={pending()} onClick={refresh}><RefreshCw/></button>
        </div>
        <Show when={status() || snapshot()?.inRaid}>
          <p role="status">{status() ? t()[status()!] : t().raid}</p>
        </Show>
        <div ref={list} class="iv-list">
          <For each={rows()} fallback={<p>{snapshot() ? t().empty : '…'}</p>}>{row => (
            <article>
              <Show when={row.image} fallback={<Package/>}><img src={row.image} alt="" loading="lazy"/></Show>
              <div>
                <strong title={row.name}>{row.name}</strong>
                <small>#{row.cfg} · [{row.slot}]</small>
              </div>
              <Show when={edit() === row} fallback={
                <>
                  <b>{row.durMax ? row.durCur + '/' + row.durMax : '× ' + row.count}</b>
                  <Show when={!snapshot()?.inRaid && (!row.durMax || row.durCur < row.durMax)}>
                    <button title={t().edit} disabled={pending()} onClick={() => { setCount(String(row.count)); setEdit(row); }}><Pencil/></button>
                  </Show>
                </>
              }>
                <Show when={!row.durMax} fallback={<button disabled={pending()} onClick={() => submit(row)}><Wrench/>{t().repair}</button>}>
                  <input type="number" aria-label={t().apply} value={count()} min="1" max="9999" onInput={e => setCount(e.currentTarget.value)}/>
                  <button title={t().apply} disabled={pending() || !Number.isInteger(+count()) || +count() < 1 || +count() > 9999 || +count() === row.count}
                    onClick={() => submit(row)}><Check/></button>
                </Show>
                <button title={t().close} onClick={() => setEdit(undefined)}><X/></button>
              </Show>
            </article>
          )}</For>
        </div>
        <footer>
          <span>{shortcut() ? t().key + ' Ctrl+Shift+F8' : t().noKey}</span>
          <input type="range" title={t().opacity} min="45" max="100" value={opacity()} onInput={e => setOpacity(e.currentTarget.valueAsNumber)}/>
          <span><ArrowDownToLine/>{snapshot() && new Date(snapshot()!.updated).toLocaleTimeString([], { hour12: false })}</span>
        </footer>
      </Show>
    </main>
  );
}
