import { For, Show, createMemo, type JSX } from 'solid-js';
import {
  ArrowLeft,
  Award,
  BatteryCharging,
  BookOpen,
  Box,
  Boxes,
  CalendarDays,
  ChevronRight,
  Coins,
  Crosshair,
  Gift,
  Grid2X2,
  Heart,
  KeyRound,
  Layers,
  Paintbrush,
  Package,
  ScanFace,
  Shirt,
  Shield,
  Sofa,
  Sparkles,
  Ticket,
  Trophy,
  Users,
  Wrench,
  Zap,
} from 'lucide-solid';
import type { CatalogEntry } from './localCatalog';
import type { Language } from '../i18n';
import { itemGroups, type ItemGroup, type ItemSection, type ItemTab } from './localItems';

const categories: Record<ItemGroup, [typeof Box, string, string, string, string, string]> = {
  draws: [Ticket, '抽卡资源', 'Recruitment', 'Reclutamiento', '募集資源', '모집 자원'],
  stamina: [BatteryCharging, '体力与恢复', 'Stamina', 'Resistencia y recuperación', 'スタミナ・回復', '체력 및 회복'],
  currency: [Coins, '基础货币', 'Currency', 'Monedas', '基本通貨', '기본 화폐'],
  tokens: [Layers, '兑换与活动代币', 'Exchange & event tokens', 'Fichas de canje y eventos', '交換・イベント通貨', '교환 및 이벤트 토큰'],
  dollMaterials: [Zap, '人形培养材料', 'Doll materials', 'Materiales de entrenamiento', '人形育成素材', '인형 육성 재료'],
  weaponMaterials: [Wrench, '武器强化材料', 'Weapon materials', 'Materiales de mejora de armas', '武器強化素材', '무기 강화 재료'],
  helix: [KeyRound, '神经螺旋与密钥', 'Neural Helix & keys', 'Hélice neural y teclas', 'メンタルとキー', '신경 나선과 키'],
  missions: [CalendarDays, '作战次数与入场券', 'Mission entries', 'Intentos y pases de combate', '作戦回数・入場券', '작전 횟수 및 입장권'],
  outfits: [Shirt, '服装与外观部件', 'Outfits & parts', 'Atuendos y accesorios', '衣装・パーツ', '의상 및 부품'],
  paint: [
    Paintbrush,
    '武器与配件涂装',
    'Weapon & attachment skins',
    'Aspectos de armas y accesorios',
    '武器・パーツ塗装',
    '무기 및 부착물 스킨',
  ],
  decor: [Sofa, '家具与装饰', 'Furniture & décor', 'Muebles y adornos', '家具・装飾', '가구 및 장식'],
  units: [Users, '人形与心智存档', 'Dolls & cores', 'Personajes y archivos neurales', '人形・コア', '인형 및 마인드 코어'],
  arms: [Crosshair, '武器', 'Weapons', 'Armas', '武器', '무기'],
  mods: [Wrench, '武器配件', 'Attachments', 'Accesorios de arma', '武器パーツ', '무기 부착물'],
  gifts: [Heart, '礼物与誓约', 'Gifts & vows', 'Regalos y juramentos', '贈り物・誓約', '선물 및 서약'],
  bundles: [Gift, '礼包与补给', 'Packs & supplies', 'Paquetes y suministros', 'パック・補給', '패키지 및 보급'],
  profile: [
    ScanFace,
    '头像、头像框与名片',
    'Avatars, frames & cards',
    'Avatares, marcos y tarjetas',
    'アイコン・フレーム・名刺',
    '프로필 사진, 테두리 및 명함',
  ],
  titles: [Award, '称号与徽章', 'Titles & badges', 'Títulos e insignias', '称号・バッジ', '칭호 및 배지'],
  collection: [Trophy, '藏品与纪念品', 'Collectibles', 'Coleccionables', '収集品・記念品', '수집품 및 기념품'],
  lounge: [Sofa, '休息室与生活', 'Lounge', 'Sala de descanso', '休憩室', '휴게실'],
  passes: [Ticket, '月卡与战令', 'Passes', 'Pase mensual y pase de batalla', '月間・バトルパス', '월정액 및 패스'],
  events: [BookOpen, '活动与任务', 'Events & quests', 'Eventos y misiones', 'イベント・任務', '이벤트 및 임무'],
  battle: [Shield, '演习与战斗道具', 'Drills & combat', 'Simulacros y combate', '演習・戦闘', '모의전 및 전투 아이템'],
  dark: [Boxes, '危区探遗', 'Dark Zone', 'Darkov', '危険区域', '위험 구역 탐사'],
  squad: [Package, '武装小组与元件', 'Squads & components', 'Escuadras y componentes', '武装小隊・部品', '무장 소대 및 부품'],
  special: [Sparkles, '其他特殊物品', 'Other items', 'Otros objetos', 'その他のアイテム', '기타 특수 아이템'],
};
const words = {
  zh: { index: 1, all: '全部分类', more: '查看全部', back: '返回物品总览' },
  en: { index: 2, all: 'All categories', more: 'View all', back: 'Back to items' },
  es: { index: 3, all: 'Todas las categorías', more: 'Ver todo', back: 'Volver a objetos' },
  ko: {
    index: 5,
    all: '전체 분류',
    more: '모두 보기',
    back: '아이템 목록으로',
  },
  ja: { index: 4, all: '全カテゴリ', more: 'すべて表示', back: 'アイテム一覧に戻る' },
} as const;
export const categoryName = (key: ItemGroup, language: Language) => categories[key][words[language].index];

type Props = { language: Language; sections: ItemSection[]; pick: (key: ItemGroup | '') => void };

export function ItemHeading(p: { language: Language; back: () => void }) {
  return (
    <div class="lo-item-breadcrumb">
      <button type="button" onClick={p.back}>
        <ArrowLeft size={17} />
        {words[p.language].back}
      </button>
    </div>
  );
}

export function ItemFilters(p: {
  language: Language;
  tabs: ItemTab[];
  value: string;
  all: string;
  change: (id: string) => void;
}) {
  const name = (tab: ItemTab) => tab.names[words[p.language].index - 1];
  return (
    <Show when={p.tabs.length > 1}>
      <div class="lo-item-tabs" role="group" aria-label={words[p.language].all}>
        <button type="button" aria-pressed={!p.value} onClick={() => p.change('')}>
          {p.all}
        </button>
        <For each={p.tabs}>
          {(tab) => (
            <button
              type="button"
              title={name(tab) + ' · ' + tab.count}
              aria-pressed={tab.id === p.value}
              onClick={() => p.change(tab.id === p.value ? '' : tab.id)}
            >
              {name(tab)}
            </button>
          )}
        </For>
      </div>
    </Show>
  );
}

export function ItemPicker(p: Props & { value: ItemGroup | '' }) {
  const counts = createMemo(() => new Map(p.sections.map((s) => [s.key, s.entries.length])));
  return (
    <label class="lo-item-picker">
      <Grid2X2 size={15} />
      <select
        value={p.value}
        aria-label={words[p.language].all}
        onChange={(e) => p.pick(e.currentTarget.value as ItemGroup | '')}
      >
        <option value="">{words[p.language].all}</option>
        <For each={itemGroups}>
          {(key) => (
            <option value={key}>
              {categoryName(key, p.language)} · {counts().get(key) ?? 0}
            </option>
          )}
        </For>
      </select>
    </label>
  );
}

export function ItemOverview(p: Props & { selected: number; tile: (entry: CatalogEntry) => JSX.Element }) {
  return (
    <For each={p.sections}>
      {(section) => {
        const Icon = categories[section.key][0];
        const label = () => categoryName(section.key, p.language);
        const preview = createMemo(() => {
          const rows = section.entries.slice(0, 6);
          // Returning from a full category should keep the selected item in view.
          if (rows.length === 6 && !rows.some((e) => e.id === p.selected)) {
            const picked = section.entries.find((e) => e.id === p.selected);
            if (picked) rows[5] = picked;
          }
          return rows;
        });
        return (
          <section class="lo-item-section" data-category={section.key} aria-label={label()}>
            <h3>
              <Icon size={17} />
              {label()}
              <code>{section.entries.length.toLocaleString()}</code>
              <Show when={section.entries.length > 6}>
                <button onClick={() => p.pick(section.key)} aria-label={words[p.language].more + ' · ' + label()}>
                  {words[p.language].more}
                  <ChevronRight size={14} />
                </button>
              </Show>
            </h3>
            <div class="lo-item-row">
              <For each={preview()}>{p.tile}</For>
            </div>
          </section>
        );
      }}
    </For>
  );
}
