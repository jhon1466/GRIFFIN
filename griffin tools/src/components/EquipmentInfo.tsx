import { For, Show, type JSX } from 'solid-js';
import { Layers, UserRound } from 'lucide-solid';
import { outfits, weapons } from './localEquipment';
import { catalogLabel } from './catalogLabels';
import { directoryText, Trait } from './CatalogFilters';
import type { Language } from '../i18n';

export function OutfitTags(p: { id: number; language: Language; compact?: boolean }) {
  return (
    <Show when={outfits.get(p.id)}>
      {(item) => (
        <span class="lo-outfit-tags">
          <b data-label={item().kind}>{catalogLabel(item().kind, p.language)}</b>
          <b data-tier={item().grade}>T{item().grade}</b>
          <Show when={item().parts}>
            <b data-label="parts">
              <Layers size={12} />
              {catalogLabel('可换部件', p.language)}
            </b>
          </Show>
          <Show when={!p.compact}>
            <For each={item().routes}>{(r) => <b data-label="route">{catalogLabel(r, p.language)}</b>}</For>
            <For each={item().tags}>{(v) => <b>{catalogLabel(v, p.language)}</b>}</For>
          </Show>
        </span>
      )}
    </Show>
  );
}

type Arm = { id: number; doll: (id: number) => string; language: Language };

function WeaponStats(p: { type: string; rank: number; language: Language }) {
  return (
    <span class="lo-weapon-stats">
      <Trait value={p.type} label={catalogLabel(p.type, p.language)} />
      <span class="lo-stars" data-rank={p.rank}>
        {'★'.repeat(p.rank)}
      </span>
    </span>
  );
}

export function WeaponCaption(p: Arm & { name: string }) {
  const model = () => weapons.get(p.id);
  return (
    <>
      <code class="lo-id">#{p.id}</code>
      <span class="lo-weapon-name">
        <strong>{p.name}</strong>
        <Show when={model()}>
          {(item) => (
            <span class="lo-owner-names">
              <For
                each={item().links}
                fallback={<span class="lo-relation">{catalogLabel('通用', p.language)}</span>}
              >
                {(link) => (
                  <span class="lo-relation" data-kind={link.relation}>
                    <b>{catalogLabel(link.relation, p.language)}</b> {p.doll(link.doll)}
                  </span>
                )}
              </For>
            </span>
          )}
        </Show>
      </span>
      <Show when={model()}>
        {(item) => <WeaponStats language={p.language} type={item().type} rank={item().rank} />}
      </Show>
    </>
  );
}

export function WeaponInfo(p: Arm & { portrait: (id: number) => JSX.Element }) {
  return (
    <Show when={weapons.get(p.id)}>
      {(item) => (
        <section class="lo-weapon-info">
          <WeaponStats language={p.language} type={item().type} rank={item().rank} />
          <h3>
            <UserRound size={17} />
            {directoryText[p.language].owner}
            <Show when={item().links.length} fallback={<span>{catalogLabel('通用', p.language)}</span>}>
              <code>{item().links.length}</code>
            </Show>
          </h3>
          <Show when={item().links.length}>
            <div class="lo-weapon-owners">
              <For each={item().links}>
                {(link) => (
                  <div class="lo-owner">
                    <span class="lo-art lo-portrait">{p.portrait(link.doll)}</span>
                    <span>
                      {p.doll(link.doll)}
                      <code>#{link.doll}</code>
                    </span>
                    <span class="lo-relation" data-kind={link.relation}>
                      <b>{catalogLabel(link.relation, p.language)}</b>
                    </span>
                  </div>
                )}
              </For>
            </div>
          </Show>
        </section>
      )}
    </Show>
  );
}
