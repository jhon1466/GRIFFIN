# GF2 field catalog + real payment (upstream notes for GRIFFIN)

Two additions for GRIFFIN 1.0.30:

1. **Field-level catalog** of what the client actually requires, extracted from the
   client's decrypted il2cpp metadata (versioned: CN PC 4.0.5136 / STC 1152911).
2. **Real payment implementation**: GRIFFIN's SDKServer has **no payment endpoints**
   (`order` / `create_order_qr` / `qr_confirm` / `recharge` / `purchase` / `goods` = 0 hits),
   so cash shop items cannot be bought. The flow below was verified working on a
   NTRSimulator-based server and is a drop-in for `Griffin.SDKServer`.

## Version matrix

| Item | This data | GRIFFIN 1.0.30 |
|---|---|---|
| Client | CN PC **4.0.5136** | announces 4.0.5136 / 4.0.5137 / 4.0.5171 |
| STC tables | **1152911** (bv 1151806) | **1214807** (auto-downloaded at first start) |
| ab / resource version | 4.0.5136.**15157.29186** | announces 4.0.5136.**15428.29758** |
| Client type | **modified Unity build** (metadata header differs from official) | official or modded |
| Metadata | encrypted on disk; dump only after forcing the **metadata version field to 24 (v24.4)** | not needed |
| Proto | 0.82 MB | 0.79 MB (different revision) |

Field names may differ between revisions — match by **message id + field name** before applying.

## Payment: what the client requires (from disassembly)

```
CreateOrderByQR: response.data must contain limit / param / order_id
  - limit     : must be a NON-object value (0), otherwise the rate-limit callback fires
  - param     : string (QR content)
  - order_id  : string
RequestQROrderState (/order/qr_confirm): (int)response.data == 1 → onOrderPaySuccess
```

Minimal correct responses:

```json
POST /alipay/create_order_qr
{"code":0,"msg":"ok","data":{"limit":0,"param":"https://gf2-zonepay.sunborngame.com/mock/qr?order=<id>","order_id":"<id>"}}

POST /order/qr_confirm
{"code":0,"msg":"ok","data":1}
```

The client signs but does not verify `Authorization`, so no signature check is needed.

## Delivery

A background worker polls a pending file and grants per `StorePayData` / `StoreGoodData.reward`,
then pushes `SC_Index` + `SC_Items`. Currently only the **Costume** branch is implemented —
items, weapons and currency still need branches, plus idempotency by `order_id`/`request_id`
(the client polls `qr_confirm` repeatedly).

## Files

```
data/INDEX.md                              quick lookup: id → name → proto line → field count
data/proto_fields_4.0.5136_t1152911.csv  all fields of 3,841 messages (no/name/type/cardinality)
data/field_tables_4.0.5136_t1152911.md   per-message field tables by family
data/proto_diff_1152911_vs_1214807.csv  60 field differences vs GRIFFIN's proto
data/field_catalog_4.0.5136_t1152911.csv   288 missing messages (family, id, name, req, resp)
data/field_catalog_4.0.5136_t1152911.md    same, grouped into 93 families
docs/01_字段表来源与复现.md                 reproducible extraction pipeline (CN)
docs/02_与GRIFFIN对照.md                    field-by-field comparison (CN)
docs/03_支付真接入.md                       payment details + full-coverage plan (CN)
docs/04_GRIFFIN接入清单.md                  concrete file/class checklist (CN)
tools/build_catalog.py                     regenerates the catalog from a raw report
```

Chinese docs are the authoritative ones; this file is the short English summary.
Happy to open PRs split as: `feat(sdk): payment endpoints`, `feat(shop): grant worker`,
`docs: field catalog + extraction method`.
