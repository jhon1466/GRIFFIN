# 02 · Campos requeridos vs. estado actual de GRIFFIN

> Base de estos datos: CN PC **4.0.5136** / tablas STC **1152911** (recopilado el 2026-11-11)
> Comparado con: GRIFFIN **1.0.30** (commit d361c23, tablas STC **1214807**)
> Conclusión: GRIFFIN no rellena "campo por campo lo que exige el cliente", sino "lo necesario para que el flujo funcione".
> La tabla siguiente muestra las diferencias para cubrirlas por partes.

## 1. Diferencias generales

| Dimensión | Este catálogo (NTRSimulator modificado) | GRIFFIN 1.0.30 |
|---|---|---|
| Mensajes del cliente (CS) | 1020 | según su proto (más completo) |
| Handlers implementados | 176 / 960 (18 %) | ~430 / 1020 (42 %) |
| Estrategia de campos | alineado campo por campo (objetivo de este catálogo) | lo necesario; lo que falta se rodea con otro mecanismo |
| Modelo de combate | lo calcula el cliente + el servidor lo reproduce (necesita campos completos) | lo calcula el cliente + el servidor **valida el resultado** (no necesita campos completos) |
| Versión de tablas | 1152911 | 1214807 (se descargan del CDN al arrancar) |

## 2. Ejemplo: `SC_StageStart.StageBattle` (26 campos)

| # | Campo | Este catálogo | GRIFFIN `CreateBattle` |
|---|---|---|---|
| 1 | `id` | no se rellena | **sí** (long aleatorio) |
| 2 | `stc_stage_id` | sí | **sí** |
| 3 | `stage_class` | no | **sí** (enum desde StageData) |
| 4 | `random_seed` | no | **sí** (aleatorio) |
| 5 | `battle_level` | no | **sí** (nivel recomendado / nivel héroe) |
| 6 | `battle_enchantments` | no | no |
| 7 | `side` | no (prioridad alta) | **sí** (PlayerSide) |
| 8 | `user_sides` | no | **sí** (uid → PlayerSide) |
| 9 | `camps` | no por defecto (variable de entorno) | no |
| 10 | `result` | no (solo en fase de resultado) | no |
| 11 | `auto` | no | **sí** |
| 12 | `events` | no | no |
| 13 | `monster_offensive` | no | no |
| 14 | `extra_slg_undo_times` | no | no |
| 15 | `dz_property_value` | no | no |
| 16 | `predeployment_complated` | no | no |
| 17 | `leader_id` | sí | no (`FormationId = 0`) |
| 18 | `battle_type` | no | no |
| 19 | `weapon_weak` | no | no |
| 20 | `element_weak` | no | no |
| 21 | `formation_id` | sí (fijo 1) | **sí 0** |
| 22 | `need_sync_formation` | no | no |
| 23 | `sp_buff_choosen` | no | no |
| 24 | `is_pass` | no | no |
| 25 | `killed_chest_monster` | no | no |
| 26 | `vice_battle_info` | no | no |

Recuento: este catálogo **4 / 26**, GRIFFIN **9 / 26**.
GRIFFIN añade `id / stage_class / random_seed / battle_level / side / user_sides / auto`,
solo le falta `leader_id`; ambos dejan vacíos los 13 campos de SLG/zona oscura/debilidades/subcombate.

> Por qué GRIFFIN puede no rellenarlos: el resultado de combate lo envía el cliente y el servidor lo valida,
> así que no necesita construir el objeto de combate completo. En este catálogo el cliente
> reproduce el combate, por eso los campos deben estar completos.

## 3. Ejemplo: `Dorm` (dormitorio, 9 mensajes)

- Este catálogo (4.0.5136 / 1152911): desde 11600 `CS_Dorm` hay 9 mensajes; la respuesta no está
  definida en el proto y hay que completarla desde `dump.cs`.
- GRIFFIN (1214807): el proto tiene `MSG_SC_Dorm = 11601`, pero **no hay `message SC_Dorm`**;
  el `DormHandlerBase` generado solo tiene 4 métodos:
  `HandleDormSkinChange / HandleDormGetCharacterReward / HandleDormInfo / HandleDormSetLove`.
  → 11600 no tiene implementación, igual que la conclusión de este catálogo ("respuesta no definida en el proto").

## 4. Cómo usar la comparación (flujo sugerido para GRIFFIN)

1. Usa `field_catalog_4.0.5136_t1152911.csv` como índice y elige la familia a implementar;
2. En `Griffin.Common.Proto/protos/GF2_deobfuscated.proto` (versión 1214807) comprueba si el mensaje
   existe y si cambió el número de campo;
3. Si el campo existe → rellénalo en el handler según la lista de petición/respuesta del catálogo;
4. Si el campo desapareció o cambió de nombre → manda el proto nuevo y anota la diferencia en el catálogo;
5. Al terminar, anota en `README.md` la matriz de versiones con qué cliente/tablas se validó.

## 5. Prioridades sugeridas (impacto visible para el jugador)

| Prioridad | Familia | Motivo |
|---|---|---|
| P0 | Stage (`side/user_sides/camps` de `SC_StageStart`) | que el combate empiece bien |
| P0 | Store / pago (ver `03_real-payment.es.md`) | poder comprar artículos de pago |
| P1 | Dorm (9 mensajes) | pantalla de uso frecuente, hoy sin respuesta principal en GRIFFIN |
| P1 | Lounge / Love | interacción del lobby y visualización de afecto |
| P2 | Rouge / Sand / Guild / Monopoly | modos extra, mucho trabajo |
| P3 | Resto (Theme/Activity/Battle/Support…) | según necesidad |
