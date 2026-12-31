import settings from '../data/local-catalog-settings.json' with { type: 'json' };
import ranges from '../data/local-item-groups.json' with { type: 'json' };
import type { CatalogEntry } from './localCatalog';

export type ItemGroup = keyof typeof ranges;
export type ItemSection = { key: ItemGroup; entries: CatalogEntry[] };
export const itemGroups = Object.keys(ranges) as ItemGroup[];

// Only consecutive IDs in the bundled GM catalog are packed as [first, last].
// Keep the source order within each group so common resources are visible first.
const membership = new Map<number, ItemGroup>();
const order = new Map<number, number>();
for (const key of itemGroups) {
  for (const part of ranges[key]) {
    const [start, end] = typeof part === 'number' ? [part, part] : part;
    for (let id = start; id <= end; id++) {
      membership.set(id, key);
      order.set(id, order.size);
    }
  }
}
export const groupOf = (id: number): ItemGroup => membership.get(id) ?? 'special';

export function groupItems(entries: CatalogEntry[], query: string): ItemSection[] {
  const byGroup = new Map<ItemGroup, CatalogEntry[]>();
  for (const entry of entries) {
    const group = groupOf(entry.id);
    const bucket = byGroup.get(group);
    if (bucket) bucket.push(entry);
    else byGroup.set(group, [entry]);
  }
  const exact = Number(query);
  const sections = itemGroups.flatMap((key) => {
    const rows = byGroup.get(key);
    if (!rows) return [];
    rows.sort(
      (a, b) =>
        Number(b.id === exact) - Number(a.id === exact) ||
        Number(!!b.image) - Number(!!a.image) ||
        (order.get(a.id) ?? Infinity) - (order.get(b.id) ?? Infinity) ||
        a.id - b.id
    );
    return [{ key, entries: rows }];
  });
  return sections.sort((a, b) => Number(b.entries[0].id === exact) - Number(a.entries[0].id === exact));
}

// Match the canonical catalog name and asset key rather than the translated
// caption. The first matching tab wins, so every item remains reachable once.
type ItemRule = [
  string,
  string,
  string,
  string,
  string,
  RegExp | ((entry: CatalogEntry, isDoll: (id: number) => boolean) => boolean),
];
const weaponTabs: ItemRule[] = [
  ['手枪', 'Handguns', 'HG', 'ハンドガン', '권총', /^手枪$|【手枪】/],
  ['冲锋枪', 'SMG', 'SMG', 'SMG', '기관단총', /^冲锋枪$|【冲锋】/],
  ['狙击枪', 'Snipers', 'RF', '狙撃銃', '저격총', /^狙击枪$|【狙击】/],
  ['突击步枪', 'AR', 'AR', 'AR', '돌격소총', /^突击步枪$|【突击】/],
  ['刀', 'Blades', 'Cuchilla', '刀', '도검', /^刀$|【刀】/],
  ['机枪', 'MG', 'MG', 'マシンガン', '기관총', /^机枪$|【机枪】/],
  ['霰弹枪', 'Shotguns', 'SG', 'ショットガン', '산탄총', /^霰弹枪$|【霰弹】/],
];
const itemRules: Partial<Record<ItemGroup, ItemRule[]>> = {
  profile: [
    ['人形头像', 'Portraits', 'Avatares', 'アイコン', '인형 프로필', /绘像·|Avatar_Head|Icon_Head_Player/],
    ['头像框', 'Frames', 'Marcos de avatar', 'フレーム', '테두리', /绘像框|HeadFrame/],
    [
      '名片主题',
      'Themes',
      'Temas',
      '名刺テーマ', '명함 테마',
      (e) => e.id === settings.profileDefaults.theme || !!e.aliases?.[0]?.includes('CommanderInfo_Theme'),
    ],
    [
      '名片',
      'Cards',
      'Tarjetas',
      '名刺', '명함',
      (e) => e.id === settings.profileDefaults.card || !!e.aliases?.[0]?.includes('CommanderInfo'),
    ],
  ],
  titles: [
    ['入队', 'Joining', 'Ingreso', '加入', '합류', /Title_GunGet|·入队/],
    ['契合度', 'Affinity', 'Afinidad', '好感度', '호감도', /Title_Love/],
    ['闪耀星愿', 'Star wish', 'Estrella resplandeciente', '星願', '별빛 소원', /Title_WorldBoss/],
    ['演习', 'Drills', 'Simulacro', '演習', '모의전', /Title_(High)?PVP/],
    ['徽章', 'Badges', 'Insignias', '勲章', '배지', /徽记|勋章|奖章|Icon_Medal/],
  ],
  helix: [
    ['共键', 'Common', 'Teclas comunes', '共通', '공용 키', /^共键·/],
    ['固键', 'Fixed', 'Teclas fijas', '固有', '고정 키', /^固键·/],
    ['契合键', 'Affinity', 'Teclas de afinidad', '好感度', '호감도 키', /^契合键·/],
    ['跃键', 'Expansion', 'Teclas de expansión', '拡張', '도약 키', /^跃键·/],
    ['链式键', 'Chain', 'Teclas de cadena', '連鎖', '연쇄 키', /链式键/],
  ],
  dollMaterials: [
    ['培养材料', 'Training', 'Formación', '育成', '육성 재료', /战场报告|数据链路|升级材料/],
    ['存量条', 'Memory', 'Barra de Existencias', 'メモリ', '비축량', /存量条/],
    ['转录导体', 'Conductors', 'Conductores de transcripción', '導体', '전사 전도체', /转录导体/],
    ['生长数据', 'Growth', 'Datos de crecimiento', '成長データ', '성장 데이터', /RemouldingPattern_Data/],
  ],
  weaponMaterials: [
    ['武器蓝图', 'Blueprints', 'Planos de armas', '設計図', '무기 설계도', /^武器蓝图/],
    ['解析图纸', 'Analysis', 'Planos de análisis', '解析図面', '분석 도면', /解析图纸/],
    ['专用说明', 'Manuals', 'Manuales', '説明書', '전용 설명서', /^专用说明/],
    ['强化材料', 'Materials', 'Materiales', '強化素材', '강화 재료', /机件|正极核|负极管|芯片|晶体|黏胶/],
  ],
  outfits: [
    ['衣装', 'Outfits', 'Atuendos', '衣装', '의상', /^衣装·|初始皮肤|Item_Icon_Skin|^Skin_/],
    ['光效', 'Effects', 'Efectos', 'エフェクト', '광원 효과', /^光效/],
    ['衣装部件', 'Parts', 'Accesorios de atuendo', 'パーツ', '의상 부품', /ClothesMod/],
  ],
  paint: [
    ['武器涂装', 'Weapons', 'Aspectos de armas', '武器', '무기 스킨', /^(ES_)?Weapon_/],
    ['配件涂装', 'Attachments', 'Aspectos de accesorios', 'パーツ', '부착물 스킨', /^WeaponPart_/],
  ],
  decor: [
    ['卧室', 'Bedroom', 'Dormitorio', '寝室', '침실', /Furniture_Bedroom/],
    ['娱乐区', 'Recreation', 'Ocio', '娯楽', '오락 구역', /Furniture_(Game|Play|Pool|Video|Fitness)/],
    ['餐饮区', 'Dining', 'Comedor', '食堂', '식사 구역', /Furniture_(Dining|Kitchen|Bar)/],
    ['公共区', 'Common', 'Comunes', '共用', '공용 구역', /Furniture_(Public|Corridor|Stair)/],
    ['贴纸', 'Stickers', 'Pegatinas', 'ステッカー', '스티커', /sticker/i],
  ],
  units: [
    ['人形', 'Dolls', 'Personajes', '人形', '인형', (e, isDoll) => isDoll(e.id)],
    ['心智存档', 'Cores', 'Archivos neurales', 'コア', '마인드 코어', /心智/],
    ['素体', 'Bodies', 'Cuerpos', '素体', '소체', /素体/],
  ],
  arms: weaponTabs,
  mods: weaponTabs,
  bundles: [
    ['配件箱', 'Attachments', 'Cajas de accesorios', 'パーツ箱', '부착물 상자', /配件|WeaponPart/],
    ['自选箱', 'Choice', 'Cajas de selección', '選択箱', '선택 상자', /自选|甄选/],
    ['特别赠礼', 'Special gifts', 'Regalos especiales', '贈り物', '특별 선물', /特别赠礼/],
    ['物资补给', 'Supplies', 'Suministros', '補給', '물자 보급', /补给|物资|材料|数据|MaterialBox/],
    ['礼包', 'Packs', 'Paquetes', 'パック', '패키지', /礼包|礼盒|GiftBox/],
  ],
  collection: [
    ['奇忆', 'Memories', 'Curiosidades', '思い出', '특별한 기억', /奇忆|Handmade/],
    ['念物', 'Mementos', 'Recuerdos de deseo', '記念品', '기념품', /佳愿念物|3DWish/],
    ['休息室', 'Lounge', 'Sala de descanso', '休憩室', '휴게실', /Icon_Lobby/],
    ['纪念章', 'Medals', 'Medallas', 'メダル', '기념 배지', /徽章|纪念章|勋章/],
  ],
  lounge: [
    ['秘方', 'Recipes', 'Recetas', 'レシピ', '비법', /秘方|Recipe/],
    ['食材', 'Ingredients', 'Ingredientes', '食材', '식재료', /Ingredients/],
    ['料理', 'Meals', 'Platos', '料理', '요리', /Buff_Cook/],
    ['种植', 'Garden', 'Cultivo', '栽培', '재배', /Planting/],
    ['故事', 'Stories', 'Historias', '物語', '스토리', /Lobby_(Story|Dual)/],
  ],
  events: [
    ['咖啡厅', 'Café', 'Café', 'カフェ', '카페', /ActivityCafe/],
    ['猫咖', 'Cat café', 'Café gatuno', '猫カフェ', '고양이 카페', /KittyCafe/],
    ['心愿', 'Wishes', 'Deseos', '願い', '소원', /Icon_Wish/],
    ['档案与线索', 'Clues', 'Archivos y pistas', '手がかり', '기록 및 단서', /ArchivesCenter|Icon_Clue|Rouge2_Precious/],
    ['公会战', 'Guild', 'Batalla de gremios', 'ギルド', '길드전', /Icon_Guildwar/],
  ],
  battle: [
    ['芯片', 'Chips', 'Chips', 'チップ', '칩', /Rogue_Chip|Rouge2_Chip/],
    ['增益', 'Buffs', 'Mejoras', '強化', '버프', /MythicBuff/],
    ['地图', 'Maps', 'Mapas', 'マップ', '지도', /地图/],
    ['人形', 'Dolls', 'Personajes', '人形', '인형', /Icon_Gun_/],
    ['兵械', 'Machines', 'Máquinas', '兵器', '기계', /Icon_Monster/],
  ],
  dark: [
    ['武器', 'Weapons', 'Armas', '武器', '무기', /^(ES_)?Weapon_|es_weapon_/],
    ['配件', 'Mods', 'Accesorios', 'パーツ', '부착물', /es_(WeaponMod|Equip_Mod)/],
    ['防具', 'Armor', 'Armaduras', '防具', '방어구', /es_(Helmet|Body|Armor)/],
    ['弹药', 'Ammo', 'Munición', '弾薬', '탄약', /Bullet|Shotgun|Projectile/],
    ['物资', 'Supplies', 'Suministros', '物資', '물자', /es_(material|Restore|Backpack)/],
  ],
  squad: [
    ['元件', 'Components', 'Componentes', '部品', '부품', /Support_Standardpart/],
    ['核心芯片', 'Cores', 'Chips de núcleo', 'コア', '코어 칩', /Support_Corechip/],
    ['弹药', 'Ammo', 'Munición', '弾薬', '탄약', /Support_Ammo/],
    ['许可密钥', 'Keys', 'Claves de acceso', 'キー', '허가 키', /许可密钥/],
  ],
};

export type ItemTab = { id: string; names: string[]; count: number };
export function itemTabs(
  key: ItemGroup | '',
  entries: CatalogEntry[],
  weaponType: (id: number) => string | undefined,
  isDoll: (id: number) => boolean
) {
  const rules = key && itemRules[key];
  const ids = new Map<number, string>();
  const tabs: ItemTab[] = [];
  if (rules) {
    const choices = [...rules, ['其他', 'Other', 'Otros', 'その他', '기타', /.*/] as ItemRule];
    for (const [zh, en, es, ja, ko, test] of choices) {
      let count = 0;
      for (const entry of entries) {
        if (ids.has(entry.id)) continue;
        const match =
          typeof test === 'function'
            ? test(entry, isDoll)
            : key === 'arms'
              ? test.test(weaponType(entry.id) ?? '')
              : test.test(entry.name) || test.test(entry.aliases?.[0] ?? '');
        if (match) {
          ids.set(entry.id, zh);
          count++;
        }
      }
      if (count) tabs.push({ id: zh, names: [zh, en, es, ja, ko], count });
    }
  }
  return { ids, tabs };
}
