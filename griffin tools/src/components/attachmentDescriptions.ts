import type { Language } from '../i18n';
import type { Doll, setEffects, universal } from './attachmentModel';

// Chinese is the source text in the recommendation table. Use stable IDs for translations.
const column = { en: 0, es: 1, ja: 2, ko: 3 } as const;
type Translation = readonly [en: string, es: string, ja: string, ko: string];

const effects: Record<number, Translation> = {
  1: ['After each Ultimate, its damage, healing and shields increase by 5% per stack, up to 4 stacks.', 'Tras cada uso, el daño, la curación y los escudos de la definitiva aumentan un 5% por acumulación, hasta 4 veces.', '必殺技を使うたびに、必殺技のダメージ・回復量・シールド量が5%増加する。最大4層。', '궁극기를 사용할 때마다 궁극기의 피해량, 회복량, 보호막이 5%씩 증가합니다. 최대 4중첩.'],
  2: ['Deal 10% more targeted damage to enemies away from cover and 10% more area damage to enemies near cover.', 'Contra enemigos lejos de cobertura, el daño de precisión aumenta un 10%. Cerca de cobertura, el daño de área aumenta un 10%.', '敵が遮蔽物から離れている場合は単体ダメージが10%、近くにいる場合は範囲ダメージが10%増加する。', '적이 엄폐물에서 멀면 단일 피해가 10%, 가까우면 범위 피해가 10% 증가합니다.'],
  3: ['Deal 15% more damage to targets with a Phase debuff.', 'Inflige un 15% más de daño a objetivos con un efecto negativo de fase.', '位相デバフを受けている敵へのダメージが15%増加する。', '위상 디버프가 있는 대상에게 주는 피해가 15% 증가합니다.'],
  4: ['Hitting a weakness with an active skill grants Phase Boost I for 1 turn. Hitting two weaknesses increases damage by 10%.', 'Al explotar una debilidad con una habilidad activa, obtienes Mejora de fase I durante 1 turno. Con doble debilidad, el daño aumenta un 10%.', 'アクティブスキルで弱点を突くと位相上昇Iを1ターン獲得する。弱点を二つ突くとダメージが10%増加する。', '액티브 스킬로 약점을 공격하면 1턴간 위상 강화 I을 얻습니다. 약점 두 개를 공략하면 피해가 10% 증가합니다.'],
  5: ['An active heal that restores full HP also restores 2 Stability (limit 1 per turn).', 'Si una curación activa llena la vida del objetivo, también recupera 2 puntos de estabilidad (máximo 1 vez por turno).', '能動回復で対象のHPが最大になると、安定値をさらに2回復する。毎ターン1回まで。', '직접 회복으로 대상의 HP가 가득 차면 안정 지수를 2 추가로 회복합니다. 턴당 1회.'],
  6: ['Using a protection skill grants allies AoE Defense II for 2 turns.', 'Al usar una habilidad de protección, los aliados reciben Defensa de área II durante 2 turnos.', '防護スキルを使うと、味方に範囲防御IIを2ターン付与する。', '보호 스킬을 사용하면 아군에게 2턴간 범위 방어 II를 부여합니다.'],
  7: ['Physical damage +20%.', 'Daño físico +20%.', '物理ダメージが20%増加する。', '물리 피해가 20% 증가합니다.'],
  8: ['Burn damage +20%.', 'Daño de quemadura +20%.', '燃焼ダメージが20%増加する。', '연소 피해가 20% 증가합니다.'],
  9: ['Freeze damage +20%.', 'Daño de congelación +20%.', '氷結ダメージが20%増加する。', '빙결 피해가 20% 증가합니다.'],
  10: ['Corrosion damage +20%.', 'Daño de corrosión +20%.', '酸蝕ダメージが20%増加する。', '부식 피해가 20% 증가합니다.'],
  11: ['Electric damage +20%.', 'Daño eléctrico +20%.', '電導ダメージが20%増加する。', '전도 피해가 20% 증가합니다.'],
  12: ['Hydro damage +20%.', 'Daño hidro +20%.', '濁流ダメージが20%増加する。', '탁류 피해가 20% 증가합니다.'],
  13: ['Out-of-turn damage +25%, including support attacks, ambushes, counters and passive attacks.', 'Daño fuera de turno +25%, incluidos ataques de apoyo, emboscadas, contraataques y ataques pasivos.', '支援攻撃、待ち伏せ、反撃、パッシブ攻撃など、自ターン外のダメージが25%増加する。', '지원 공격, 매복, 반격, 패시브 공격 등 자신의 턴 밖에서 주는 피해가 25% 증가합니다.'],
  14: ['While shielded, take 15% less damage and receive 15% more healing.', 'Con escudo, recibes un 15% menos de daño y un 15% más de curación.', 'シールドがある間、被ダメージが15%減少し、被回復量が15%増加する。', '보호막이 있는 동안 받는 피해가 15% 감소하고 받는 회복량이 15% 증가합니다.'],
  15: ['Damage +12%. Melee attacks deal an additional 24% damage.', 'Daño +12%. Los ataques cuerpo a cuerpo infligen un 24% de daño adicional.', 'ダメージが12%増加し、近接ダメージはさらに24%増加する。', '피해가 12% 증가하고 근접 피해는 추가로 24% 증가합니다.'],
  16: ['While a physical summon is on the field, both it and its summoner deal 20% more damage.', 'Mientras haya una invocación física en el campo, tanto esta como quien la invocó infligen un 20% más de daño.', '自身の実体召喚物が場にいる間、自身とその召喚物のダメージが20%増加する。', '자신의 실체 소환물이 전장에 있는 동안 자신과 해당 소환물의 피해가 20% 증가합니다.'],
};

const general: Translation = [
  'For damage dealers who can crit. Keep a Phase debuff on the target to activate the set bonus.',
  'Para atacantes que pueden asestar críticos. Mantén un efecto negativo de fase en el objetivo para activar el conjunto.',
  '会心が発生するアタッカー向け。セット効果を発動するには、敵に位相デバフを維持する必要があります。',
  '치명타를 낼 수 있는 딜러에게 적합합니다. 세트 효과를 받으려면 대상에게 위상 디버프를 유지하세요.',
];

const methods: Record<string, Translation> = {
  '按攻略的套装与词条顺序分配': ['Uses the set and substat order in the guide.', 'Sigue el conjunto y el orden de atributos de la guía.', '攻略のセットと特性の順に合わせています。', '공략의 세트와 옵션 순서를 따릅니다.'],
  '按条件或攻略图整理': ['Based on the build conditions or images in the guide.', 'Se basa en las condiciones o imágenes de la guía.', '運用条件や攻略画像をもとに選んでいます。', '운용 조건이나 공략 이미지를 참고했습니다.'],
};

const notes: Record<number, Translation> = {
  1001: ['Frequent close-range hits. Melee strikes benefit from both bonuses.', 'Ataques frecuentes a corta distancia. Los golpes cuerpo a cuerpo reciben ambas bonificaciones.', '接近して連撃。近接攻撃には両方の効果が乗ります。', '근접 연타로 두 가지 피해 증가 효과를 모두 받습니다.'],
  1008: ['Follow-up shots after marking also benefit if the target already has a Phase debuff.', 'Si el objetivo ya tiene un efecto negativo de fase, los disparos tras marcarlo también reciben la bonificación.', '連携対象に位相デバフがあると、マーク後の追撃にも有効です。', '협공 대상에게 위상 디버프가 있으면 표식 후 추격 사격에도 적용됩니다.'],
  1009: ['Heal a single ally to full HP to restore Stability as well.', 'Cura por completo a un aliado para recuperar también su estabilidad.', '単体回復でHPを最大にし、安定値も回復します。', '아군 한 명의 HP를 가득 채워 안정 지수도 회복합니다.'],
  1013: ['Break Stability for an Electric team while boosting personal Electric damage.', 'Reduce la estabilidad enemiga y potencia el daño propio en equipos eléctricos.', '電導編成で安定値を削り、自身の電導ダメージも強化します。', '전도 조합에서 안정 파괴를 돕고 자신의 전도 피해도 높입니다.'],
  1015: ['Slow enemies, then hit the group with mostly Physical damage.', 'Ralentiza a los enemigos y ataca en área con daño principalmente físico.', '減速後に範囲攻撃を行う物理型です。', '감속 후 물리 위주의 범위 공격을 사용합니다.'],
  1017: ['Defensive build. Protection skills also help allies resist area attacks.', 'Defensa. Las habilidades de protección ayudan al equipo a resistir ataques de área.', '防護スキルで味方の範囲防御を補う防衛型です。', '보호 스킬로 아군의 범위 방어를 보강하는 방어형입니다.'],
  1021: ['Pair with Mechty to convert area support attacks to Corrosion.', 'Combina con Mechty para convertir los ataques de apoyo en área en daño de corrosión.', 'ミシュティと組み、範囲支援攻撃を酸蝕に変換します。', '미슈티와 함께 범위 지원 공격을 부식 피해로 전환합니다.'],
  1022: ['Equip the Burn conversion key for Burn follow-ups.', 'Usa la llave de conversión a quemadura para los ataques de seguimiento.', '燃焼変換キーを装備し、燃焼追撃を強化します。', '연소 전환 키를 장착해 연소 추격을 강화합니다.'],
  1023: ['For bosses when the team can maintain a Phase debuff.', 'Para jefes si el equipo mantiene un efecto negativo de fase.', '位相デバフを維持できる編成でのボス戦向けです。', '위상 디버프를 유지할 수 있는 보스전 조합용입니다.'],
  1024: ['Heal wounded allies to full HP first to restore Stability.', 'Prioriza curar por completo a los aliados heridos para recuperar estabilidad.', '負傷した味方のHPを全回復させて安定値を補います。', '부상당한 아군의 HP를 가득 채워 안정 지수를 회복합니다.'],
  1025: ['Use at V2 or higher once the main skills deal Hydro damage.', 'A partir de V2, cuando las habilidades principales inflijan daño hidro.', '凸2以上で主力スキルが濁流ダメージになってから使います。', '2돌 이상에서 주력 스킬이 탁류 피해로 바뀐 뒤 사용합니다.'],
  1026: ['Apply a Corrosion debuff to trigger the set on later attacks.', 'Aplica un efecto negativo de corrosión para activar el conjunto en ataques posteriores.', '自身で酸蝕デバフを付与し、次の攻撃からセット効果を発動します。', '직접 부식 디버프를 부여하고 후속 공격으로 세트 효과를 발동합니다.'],
  1027: ['Equip the Burn conversion key to focus on Burn support attacks.', 'Usa la llave de conversión a quemadura para potenciar los ataques de apoyo de este tipo.', '燃焼変換キーを装備し、燃焼支援攻撃を優先して強化します。', '연소 전환 키를 장착하고 연소 지원 공격을 우선 강화합니다.'],
  1028: ['Heal and deal extra damage. The set boosts damage against debuffed targets. Healing relies on substats.', 'Combina curación y daño. El conjunto potencia el daño contra enemigos debilitados. La curación depende de los atributos.', '回復兼サブ火力。セットはデバフ中の敵への火力のみを補い、回復は特性で伸ばします。', '회복과 보조 딜을 병행합니다. 세트는 디버프 대상 피해만 높이므로 회복은 옵션으로 보완합니다.'],
  1029: ['Use a Hydro damage key and keep enough durability for the front line.', 'Usa una llave de daño hidro sin descuidar la resistencia en primera línea.', '濁流火力を強化するキーを装備し、前衛の耐久力も確保します。', '탁류 피해 강화 키를 장착하고 전열 생존력도 챙깁니다.'],
  1032: ['Build stacks for Physical damage. Watch the crit rate cap in combat.', 'Acumula afinación para hacer daño físico. Vigila el límite de probabilidad de crítico en combate.', '調律を重ねて物理火力を出します。戦闘中の会心率上限に注意。', '조율을 쌓아 물리 피해를 줍니다. 전투 중 치명타 확률 상한에 주의하세요.'],
  1033: ['V4+. Boost Electric follow-ups against targets with broken Stability.', 'V4 o más. Mejora los disparos eléctricos adicionales contra objetivos sin estabilidad.', '4凸以上で、安定崩壊した敵への電導追撃を重視します。', '4돌 이상에서 안정이 파괴된 적에게 가하는 전도 추가 사격을 강화합니다.'],
  1034: ['Boost single-target damage on turn and Freeze ambushes off turn.', 'Potencia el daño individual en tu turno y las emboscadas de congelación fuera de él.', '自ターンの単体火力とターン外の氷結待ち伏せを強化します。', '자신의 턴에는 단일 피해를, 턴 밖에서는 빙결 매복을 강화합니다.'],
  1035: ['Support an Electric team and boost personal Electric damage.', 'Apoya al equipo eléctrico y potencia el daño eléctrico propio.', '電導編成の支援役として自身の電導ダメージも強化します。', '전도 조합을 지원하며 자신의 전도 피해도 강화합니다.'],
  1036: ['Focus on healing. Fully healing allies also restores Stability.', 'Prioriza la curación. Al llenar la vida de un aliado también recupera estabilidad.', '回復支援向け。味方のHPを全回復すると安定値も回復します。', '회복 지원용입니다. 아군의 HP를 가득 채우면 안정 지수도 회복합니다.'],
  1037: ['Multi-hit attacks at close range benefit from the melee bonus.', 'Los golpes múltiples a corta distancia aprovechan la bonificación cuerpo a cuerpo.', '接近して連撃を行い、近接ボーナスを活かします。', '근거리 다단 공격으로 근접 피해 보너스를 활용합니다.'],
  1038: ['Physical area damage without a key that changes the primary damage type.', 'Daño físico de área sin una llave que cambie el tipo de daño principal.', '主力の属性を変えるキーを付けず、物理範囲攻撃を重視します。', '주력 피해 속성을 바꾸는 키 없이 물리 범위 공격을 강화합니다.'],
  1039: ['Shield support. Repeated Ultimates strengthen later shields.', 'Apoyo con escudos. Cada uso de la definitiva refuerza los escudos posteriores.', '必殺技を繰り返して以降のシールドを強化する支援型です。', '궁극기를 반복해서 사용해 다음 보호막을 강화하는 지원형입니다.'],
  1040: ['Boost personal Physical damage even when the robot is absent.', 'Potencia el daño físico propio incluso sin el robot en el campo.', 'ロボットの有無にかかわらず本体の物理火力を強化します。', '로봇이 없어도 본체의 물리 피해를 높입니다.'],
  1041: ['Slow groups and boost Freeze area attacks and follow-ups.', 'Ralentiza grupos y mejora los ataques de área y seguimiento de congelación.', '敵集団を減速し、氷結の範囲攻撃と追撃を強化します。', '적 무리를 감속시키고 빙결 범위 공격과 추격을 강화합니다.'],
  1042: ['Prioritize survival to share damage and protect allies.', 'Prioriza sobrevivir para compartir el daño y proteger al equipo.', 'ダメージを肩代わりして味方を守るため、生存を優先します。', '피해를 분담하고 아군을 지키기 위해 생존력을 우선합니다.'],
  1043: ['Use Laceration in a Physical team to boost personal Physical attacks.', 'Usa desgarro en un equipo físico y potencia tus ataques físicos.', '裂傷を活かす物理編成で自身の物理攻撃を強化します。', '열상을 활용하는 물리 조합에서 자신의 물리 공격을 강화합니다.'],
  1044: ['Lay Burn tiles for the team and boost personal Burn attacks.', 'Crea casillas de fuego para el equipo y potencia tus ataques de quemadura.', '燃焼編成で燃焼マスを展開し、自身の燃焼攻撃を強化します。', '연소 조합에서 연소 타일을 깔고 자신의 연소 공격을 강화합니다.'],
  1045: ['Dash after moving, apply Negative Charge and boost Electric damage.', 'Carga tras moverte, aplica carga negativa y potencia el daño eléctrico.', '移動後に突撃して負電荷を付与し、電導ダメージを強化します。', '이동 후 돌격해 음전하를 부여하고 전도 피해를 강화합니다.'],
  1047: ['High-investment Hydro team. Prioritize HP for summon damage and healing.', 'Equipo hidro de alto nivel de mejora. Prioriza la vida para el daño de invocaciones y la curación.', '高凸の濁流編成向け。召喚物の火力と回復のためHPを優先します。', '고돌파 탁류 조합에서 소환물 피해와 회복을 위해 HP를 우선합니다.'],
  1048: ['Focus marks and Burn attacks on a single target.', 'Concentra marcas y ataques de quemadura en un solo objetivo.', 'マークと燃焼攻撃で単体火力を伸ばします。', '표식과 연소 공격으로 단일 대상 피해를 높입니다.'],
  1049: ['Stack debuffs to deal damage in a Corrosion team.', 'Acumula efectos negativos para infligir daño en un equipo de corrosión.', '酸蝕編成でデバフを重ねて火力を出します。', '부식 조합에서 디버프를 쌓아 피해를 줍니다.'],
  1050: ['Hydro damage for clearing stages at V6. Set choice matters less at lower ranks.', 'Daño hidro para avanzar en V6. En rangos inferiores hay poca diferencia entre conjuntos.', '6凸のステージ攻略用に濁流を強化します。低凸ではセット間の差は小さめです。', '6돌 스테이지 공략용으로 탁류를 강화합니다. 저돌파에서는 세트 간 차이가 작습니다.'],
  1051: ['Prioritize converted Corrosion damage in a team built for area support attacks.', 'En equipos de apoyo en área, prioriza el daño convertido en corrosión.', '範囲連携編成で変換後の酸蝕ダメージを優先します。', '범위 협공 조합에서 전환된 부식 피해를 우선 강화합니다.'],
  1052: ['Clear groups with area Corrosion damage and consecutive Ultimates.', 'Elimina grupos con daño de corrosión en área y definitivas consecutivas.', '酸蝕の範囲攻撃と必殺技の連発で敵集団を一掃します。', '부식 범위 공격과 연속 궁극기로 적 무리를 정리합니다.'],
  1053: ['HP-consuming build. Keep crit damage on the first piece and prioritize flat HP and HP% on the other three.', 'Consume vida. Conserva el daño crítico en la primera pieza y prioriza vida fija y porcentual en las otras tres.', 'HP消費型。1枠目に会心ダメージを残し、残り3枠はHP実数とHP%を優先します。', 'HP 소모형입니다. 첫 부품은 치명타 피해를 유지하고 나머지 세 개는 고정 HP와 HP%를 우선합니다.'],
  1054: ['Balance ATK and crit as a damage dealer in a Physical team.', 'Equilibra ataque y crítico para infligir daño en un equipo físico.', '物理編成の火力役として攻撃力と会心を両立します。', '물리 조합 딜러로 공격력과 치명타를 함께 챙깁니다.'],
  1055: ['Keep a physical summon on the field to boost both units.', 'Mantén una invocación física en el campo para mejorar el daño de ambas unidades.', '実体召喚物を場に維持して本体と召喚物の火力を強化します。', '실체 소환물을 유지해 본체와 소환물의 피해를 높입니다.'],
  1056: ['Burst against enemies with broken Stability. Both the main and follow-up attacks count as melee.', 'Contra enemigos sin estabilidad, el golpe principal y el adicional cuentan como ataques cuerpo a cuerpo.', '安定崩壊した敵への瞬間火力を重視。主攻撃と追撃は近接扱いです。', '안정 파괴 대상에게 순간 화력을 집중합니다. 주 공격과 추가 공격 모두 근접 판정입니다.'],
  1057: ['Mark enemies with allies and boost out-of-turn Freeze attacks.', 'Marca enemigos con tus aliados y mejora los ataques de congelación fuera de turno.', '味方と敵にマークを付け、ターン外の氷結攻撃を強化します。', '아군과 함께 적에게 표식을 부여하고 턴 밖의 빙결 공격을 강화합니다.'],
  1058: ['At V3 or higher, switch to HP% if the team provides enough crit rate.', 'A partir de V3, prioriza vida porcentual si el equipo ya aporta suficiente probabilidad de crítico.', '3凸以上で会心率が足りていればHP%を優先します。', '3돌 이상에서 팀의 치명타 확률이 충분하면 HP%로 전환합니다.'],
  1059: ['Detonate Corrosion debuffs. Recheck crit rate when stacking crit buffs.', 'Detona los efectos de corrosión. Revisa la probabilidad de crítico si acumulas mejoras.', '酸蝕デバフを起爆します。会心バフが多い時は会心率を再確認してください。', '부식 디버프를 폭발시킵니다. 치명타 버프가 많으면 수치를 다시 확인하세요.'],
  1060: ['Blade area burst. The main attack benefits from the extra melee bonus.', 'Daño explosivo de área con espada. El ataque principal recibe la bonificación cuerpo a cuerpo.', '刀の範囲瞬間火力向け。主力攻撃に近接の追加効果が乗ります。', '도검 범위 폭딜용입니다. 주력 공격에 근접 추가 효과가 적용됩니다.'],
  1061: ['Keep defensive constructs active. Prioritize flat DEF and DEF%, then ATK.', 'Mantén las estructuras defensivas. Prioriza defensa fija y porcentual, luego ataque.', '防御構造物を維持し、防御力の実数・割合を優先して攻撃力を補います。', '방어 구조물을 유지하고 고정 방어력과 방어력%를 우선한 뒤 공격력을 보완합니다.'],
  1062: ['Boost personal Burn damage alongside tin soldiers in a Burn team.', 'Prioriza el daño de quemadura propio junto a soldados de plomo en un equipo de fuego.', '燃焼編成でブリキ兵と戦い、本体の燃焼火力を優先します。', '연소 조합에서 장난감 병사와 함께 본체의 연소 피해를 우선합니다.'],
  1063: ['Taunt and absorb hits. Prioritize HP and team protection.', 'Provoca y absorbe golpes. Prioriza la vida y la protección del equipo.', '挑発で攻撃を引き受けるため、HPと味方の保護を優先します。', '도발로 공격을 받아내며 HP와 아군 보호를 우선합니다.'],
  1064: ['Keep a physical summon active while maintaining personal damage.', 'Mantén una invocación física en juego sin descuidar el daño propio.', '実体召喚物を維持しつつ、本体の火力も確保します。', '실체 소환물을 유지하면서 본체 피해도 챙깁니다.'],
  1065: ['Combine shields with Freeze damage if crit rate is below the cap.', 'Combina escudos y daño de congelación si la probabilidad de crítico no supera el límite.', '会心率が上限を超えない前提で、氷結編成のシールドと火力を両立します。', '치명타 확률이 상한을 넘지 않을 때 빙결 조합에서 보호막과 피해를 함께 챙깁니다.'],
  1066: ['Single-target build for bosses and melee-heavy encounters.', 'Para un solo objetivo, sobre todo jefes y combates cuerpo a cuerpo.', '単体向け。ボス戦や近接攻撃の多い場面に適しています。', '보스전과 근접 공격 비중이 높은 전투에 맞춘 단일 대상 구성입니다.'],
  1067: ['V6 with a fully refined signature weapon. Prioritize flat DEF, DEF% and ATK%. Add crit damage on the first piece.', 'V6 con arma exclusiva al máximo refinamiento. Prioriza defensa fija y porcentual, ataque porcentual y daño crítico en la primera pieza.', '6凸・専用武器完凸向け。防御実数・防御%・攻撃%を優先し、1枠目で会心ダメージを補います。', '6돌에 전용 무기 최대 개조 기준입니다. 고정 방어력, 방어력%, 공격력%를 우선하고 첫 부품에 치명타 피해를 더합니다.'],
  1068: ['Focus the Burn team on marked targets to boost chain area damage.', 'Concentra al equipo de fuego en objetivos marcados para potenciar el daño de área en cadena.', '燃焼編成でマークした敵に集中攻撃し、連鎖範囲ダメージを強化します。', '연소 조합에서 표식 대상을 집중 공격해 연쇄 범위 피해를 높입니다.'],
  1069: ['Support the Burn team while boosting personal Burn attacks.', 'Apoya al equipo de fuego y potencia tus ataques de quemadura.', '燃焼編成を支援しつつ自身の燃焼攻撃を強化します。', '연소 조합을 지원하며 자신의 연소 공격을 강화합니다.'],
  1070: ['Maximize personal ranged Physical damage against one target.', 'Maximiza el daño físico a distancia contra un solo objetivo.', '遠距離からの単体物理火力を最大限に伸ばします。', '원거리 단일 대상 물리 피해를 극대화합니다.'],
  1071: ['Spread toxic mist for a Corrosion team and boost personal Corrosion damage.', 'Crea niebla tóxica para el equipo de corrosión y aumenta tu daño de corrosión.', '酸蝕編成で毒霧を展開し、自身の酸蝕火力を強化します。', '부식 조합에서 독안개를 펼치고 자신의 부식 피해를 강화합니다.'],
  1072: ['At 600 ATK with a summon active, switch to flat HP, HP% and crit.', 'Con 600 de ataque y una invocación activa, prioriza vida fija y porcentual y crítico.', '攻撃力600に達し召喚物を維持できたら、HP実数・HP%・会心を優先します。', '공격력 600을 달성하고 소환물을 유지하면 고정 HP, HP%, 치명타로 전환합니다.'],
  1073: ['Melee blade support. Boost close-range hits and follow-ups.', 'Apoyo con espada. Potencia golpes cercanos y ataques de seguimiento.', '刀による近接支援型。近距離火力と追撃を強化します。', '도검 근접 지원형으로 근거리 공격과 추격을 강화합니다.'],
  1074: ['Several elemental boosts work with resonance. Use Burn Boost as a consistent default.', 'La resonancia admite varios elementos. Por comodidad se usa Impulso de quemadura.', '共鳴には複数の属性が対応します。ここでは燃焼増幅に統一しています。', '공명에는 여러 속성을 쓸 수 있습니다. 여기서는 연소 강화로 통일했습니다.'],
  1075: ['Corrosion support attacks for this variant. Its build is separate from the original Nemesis.', 'Ataques de apoyo de corrosión para esta variante, con una configuración distinta a la de Nemesis original.', '派生形態の酸蝕連携用。通常のネメシスとは別に設定します。', '이 형태의 부식 협공용입니다. 일반 네메시스와 별도로 설정합니다.'],
  1076: ['Alternate Burn and Freeze. Use a damage bonus that works for both.', 'Alterna quemadura y congelación con una bonificación que sirve para ambas.', '燃焼と氷結を交互に使うため、両方に有効なダメージ強化を選びます。', '연소와 빙결을 번갈아 사용하므로 두 속성에 모두 적용되는 피해 증가를 선택합니다.'],
  1077: ['Keep the holographic summon active to boost both its damage and the summoner’s.', 'Mantén la invocación holográfica para aumentar su daño y el de quien la invoca.', 'ホログラム召喚物を維持し、本体と召喚物の火力を伸ばします。', '홀로그램 소환물을 유지해 본체와 소환물의 피해를 높입니다.'],
  1078: ['Boost Corrosion damage for Corrosion tiles and repeated charges.', 'Potencia el daño de corrosión de las casillas y las cargas consecutivas.', '酸蝕マスと連続突撃を軸に、主力の酸蝕火力を伸ばします。', '부식 타일과 연속 돌격을 중심으로 주력 부식 피해를 높입니다.'],
  1079: ['Keep the summoned vehicle on the field as the main damage source.', 'Mantén el vehículo invocado en el campo como fuente principal de daño.', '主な火力源となる召喚車両を場に維持します。', '주력 피해원인 소환 차량을 전장에 유지합니다.'],
  1080: ['Blade of Sin counts as melee. Equip the key to extend the melee bonus to the Ultimate.', 'Filo del pecado cuenta como ataque cuerpo a cuerpo. Usa la llave para extender la bonificación a la definitiva.', '罪の刃は近接扱いです。キーを装備して必殺技にも近接強化を適用します。', '죄의 칼날은 근접 판정입니다. 키를 장착해 궁극기에도 근접 보너스를 적용합니다.'],
  1081: ['Freeze build. Use crit damage on the first handgun part and flat ATK, ATK% and crit on the other three.', 'Congelación. Usa daño crítico en la primera pieza de pistola y ataque fijo y porcentual y crítico en las otras tres.', '氷結型。拳銃の1枠目に会心ダメージ、残り3枠に攻撃実数・攻撃%・会心を付けます。', '빙결형입니다. 권총 첫 부품에는 치명타 피해, 나머지 세 개에는 고정 공격력, 공격력%, 치명타를 넣습니다.'],
  1082: ['V6 Burn support. Excess crit rate can increase the basic attack multiplier.', 'Apoyo de quemadura en V6. El exceso de probabilidad de crítico puede mejorar el multiplicador del ataque básico.', '6凸の燃焼連携型。余った会心率で通常攻撃の倍率を伸ばせます。', '6돌 연소 협공형입니다. 초과 치명타 확률로 일반 공격 배율을 높일 수 있습니다.'],
  1083: ['Focus on Hydro. Clones do not count as physical summons. Watch the crit cap.', 'Prioriza daño hidro. Los clones no cuentan como invocaciones físicas. Vigila el límite de crítico.', '濁流火力向け。分身は実体召喚物に含まれません。会心率の上限に注意。', '탁류 피해 중심입니다. 분신은 실체 소환물이 아닙니다. 치명타 확률 상한에 주의하세요.'],
  1084: ['Focus on direct melee Hydro damage from the second skill.', 'Prioriza el daño hidro directo cuerpo a cuerpo de la segunda habilidad.', 'スキル2の近接濁流ダメージを軸に直接火力を重視します。', '두 번째 스킬의 근접 탁류 피해를 중심으로 직접 피해를 높입니다.'],
  1085: ['Melee blade burst. From V1, crit rate conversion to crit damage has a cap.', 'Daño explosivo con espada. Desde V1, la conversión de probabilidad de crítico a daño crítico tiene un límite.', '刀の近接瞬間火力型。1凸以降の会心率から会心ダメージへの変換には上限があります。', '도검 근접 폭딜형입니다. 1돌부터 치명타 확률의 치명타 피해 전환에 상한이 있습니다.'],
  1088: ['Use the elemental boost suggested in the guide for Freeze damage.', 'Para daño de congelación, usa el aumento elemental recomendado por la guía.', '氷結火力向けに攻略で推奨された属性強化を採用しています。', '빙결 딜러용으로 공략에서 추천한 속성 강화를 사용합니다.'],
  1089: ['Prioritize Electric damage as the team’s main attacker.', 'Prioriza el daño eléctrico como atacante principal.', 'メインアタッカーとして電導火力を優先します。', '주력 딜러로 전도 피해를 우선 강화합니다.'],
  1090: ['Maximize personal Physical damage while maintaining the ATK bonus for allies.', 'Maximiza el daño físico propio y conserva la mejora de ataque del equipo.', '自身の物理火力を最大限に伸ばしつつ、味方への攻撃力強化も確保します。', '자신의 물리 피해를 극대화하면서 아군 공격력 증가도 챙깁니다.'],
};

function translate(lang: Language, source: string, row: Translation | undefined) {
  return lang === 'zh' ? source : row?.[column[lang]] ?? source;
}

export function effectDescription(lang: Language, set: typeof setEffects[number]) {
  return translate(lang, set.description, effects[set.effectId]);
}

export function recommendationNote(lang: Language, doll: Doll) {
  return translate(lang, doll.community.context, notes[doll.gunId]);
}

export function universalNote(lang: Language, preset: typeof universal) {
  return translate(lang, preset.context, general);
}

export function selectionNote(lang: Language, doll: Doll) {
  const source = doll.community.selection;
  return translate(lang, source, methods[source]);
}
