import { invoke } from '@tauri-apps/api/core';
import { createEffect, createMemo, on, onCleanup } from 'solid-js';
import type { Language } from '../i18n';
import type { DarkovLabel, DarkovProfileResponse, DarkovSlotItem } from './DarkovOpsPanel';

const containers = {
  stash: ['stash', 'tabStash'],
  bag: ['bag', 'tabBag'],
  safebox: ['safeBox', 'tabSafeBox'],
  equip: ['equip', 'tabEquip'],
  attachments: ['attachmentStorage', 'tabAttachments'],
} as const;
export type ContainerKey = keyof typeof containers;
const keys = Object.keys(containers) as ContainerKey[];
export const slots = (data: DarkovProfileResponse, key: ContainerKey) => data[containers[key][0]];
export type InventoryRow = DarkovSlotItem & { name: string; image?: string };
export type Snapshot = {
  language: Language;
  tech: boolean;
  uid: number;
  inRaid: boolean;
  updated: number;
  active: ContainerKey;
  tabs: { key: ContainerKey; name: string; rows: InventoryRow[] }[];
};
export type Edit = {
  type: 'repair' | 'count';
  account: number;
  container: ContainerKey;
  row: DarkovSlotItem;
  count?: number;
};
export type ClientRequest = { type: 'ready' | 'refresh' } | Edit;
export type Reply = { type: 'snapshot'; data: Snapshot; relabel?: boolean } | { type: 'error' | 'busy' | 'saved' | 'changed' };

export const openChannel = (id: string) => new BroadcastChannel('griffin-inventory-' + id);
export const nativeWindow = (action: string, options?: { session?: string; height?: number }) =>
  invoke<boolean>('inventory_window', { action, ...options });

type SessionOptions = {
  profile: () => DarkovProfileResponse | null;
  active: () => ContainerKey;
  language: () => Language;
  available: () => boolean;
  get: (uid: number) => Promise<DarkovProfileResponse>;
  image: (id: number) => string | undefined;
  name: (id: number) => string;
  label: DarkovLabel;
  edit: (action: Edit, current: () => boolean) => Promise<boolean>;
  notify: (error: string) => void;
};

// The main webview owns the credentials and the GM request lifecycle. Only
// container rows and a small set of inventory actions cross the channel.
export function createInventoryViewer(p: SessionOptions) {
  let open: (() => void) | undefined;
  const account = createMemo(() => p.profile()?.uid);
  createEffect(on(account, target => {
    if (!target) return;
    const uid = target;
    let channel: BroadcastChannel | undefined;
    let session: string;
    let reading = false;
    let revision = 0;
    const current = () => !!channel && p.profile()?.uid === uid;
    const send = (message: Reply) => channel?.postMessage(message);
    let last: { data: DarkovProfileResponse; updated: number } | undefined;
    function publish(data: DarkovProfileResponse, relabel = false) {
      if (!current() || data.uid !== uid) return;
      if (!relabel || !last) last = { data, updated: Date.now() };
      send({ type: 'snapshot', relabel, data: {
        uid, inRaid: data.inRaid, language: p.language(), updated: last.updated, active: p.active(),
        tech: !!document.querySelector('.app-shell[data-theme="tech"]'),
        tabs: keys.map(key => ({
          key, name: p.label(containers[key][1]),
          rows: slots(data, key).map(item => ({ ...item, name: p.name(item.cfg), image: p.image(item.cfg) })),
        })),
      } });
    }
    async function handle({ data }: MessageEvent<ClientRequest>) {
      if (!current()) return;
      if (reading || !p.available()) return send({ type: 'busy' });
      const token = ++revision;
      reading = true;
      try {
        if (data.type === 'ready' || data.type === 'refresh') {
          const fresh = await p.get(uid);
          if (token !== revision || !current()) return;
          if (fresh.uid !== uid) throw Error('UID');
          publish(fresh);
        } else if ((data.type === 'count' || data.type === 'repair') &&
                   data.account === uid && keys.includes(data.container) &&
                   Number.isInteger(data.row?.slot) && data.row.slot >= 0) {
          const saved = await p.edit(data, current);
          send({ type: saved ? 'saved' : 'changed' });
        }
      } catch {
        if (token === revision) send({ type: 'error' });
      } finally {
        reading = false;
      }
    }
    // A language change must not replace a newer viewer read with the main window's older profile.
    createEffect(on(p.language, () => {
      if (last) publish(last.data, true);
    }, { defer: true }));
    createEffect(on(p.profile, data => {
      if (data && current()) {
        revision++;
        publish(data);
      }
    }));
    open = async () => {
      try {
        if (!channel) {
          session = crypto.randomUUID();
          channel = openChannel(session);
          channel.onmessage = handle;
        }
        await nativeWindow('open', { session });
        if (!current()) await nativeWindow('close');
      } catch (error) {
        p.notify(String(error));
      }
    };
    onCleanup(() => {
      open = undefined;
      if (!channel) return;
      channel.close();
      channel = undefined;
      void nativeWindow('close').catch(error => p.notify(String(error)));
    });
  }));
  return () => open?.();
}
