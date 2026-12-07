# -*- coding: utf-8 -*-
"""把 2026-11-11 的字段需求报告重整成结构化目录（CSV + Markdown 索引）。"""
import csv, io, os, re

SRC = r"E:\GF2\_旧版备份_20261208\GF2服务端缺失功能与字段需求报告_20261111.txt"
OUT = r"E:\GF2\_upstream_contribution\data"
os.makedirs(OUT, exist_ok=True)

lines = io.open(SRC, encoding="utf-8").read().splitlines()

entries = []
family = ""
pending = None
for raw in lines:
    line = raw.strip()
    m = re.match(r"^【(.+?)】", line)
    if m:
        family = m.group(1)
        continue
    m = re.match(r"^▸\s*(\d+)\s+([A-Za-z0-9_]+)", line)
    if m:
        if pending:
            entries.append(pending)
        pending = {"family": family, "msg_id": m.group(1), "name": m.group(2),
                   "request": "", "response": ""}
        continue
    if pending is None:
        continue
    m = re.match(r"^请求[:：]\s*(.*)$", line)
    if m:
        pending["request"] = m.group(1).strip()
        continue
    m = re.match(r"^响应[:：]\s*(.*)$", line)
    if m:
        pending["response"] = m.group(1).strip()
        continue
if pending:
    entries.append(pending)

# CSV
csv_path = os.path.join(OUT, "field_catalog_4.0.5136_t1152911.csv")
with io.open(csv_path, "w", encoding="utf-8-sig", newline="") as f:
    w = csv.DictWriter(f, fieldnames=["family", "msg_id", "name", "request", "response"])
    w.writeheader()
    w.writerows(entries)

# 分组统计
from collections import Counter, defaultdict
fam_count = Counter(e["family"] for e in entries)
by_fam = defaultdict(list)
for e in entries:
    by_fam[e["family"]].append(e)

# Markdown 索引
md = io.StringIO()
md.write("# 字段需求目录（客户端 CN 4.0.5136 / STC 表 1152911）\n\n")
md.write("> 本文由 `GF2服务端缺失功能与字段需求报告_20261111.txt` 机器重整而来，"
         "每条保留原始消息号、名称、请求/响应字段说明。\n")
md.write("> 版本：PC 客户端 4.0.5136 · 表版本 1152911 · 协议消息总数 1020(CS) / 2294(SC)\n\n")
md.write("| 功能族 | 缺失条数 |\n|---|---|\n")
for fam, n in fam_count.most_common():
    md.write(f"| {fam} | {n} |\n")
md.write(f"\n**合计 {len(entries)} 条**\n\n")
for fam, n in fam_count.most_common():
    md.write(f"## {fam}（{n} 条）\n\n")
    md.write("| 消息号 | 名称 | 请求字段 | 响应字段 |\n|---|---|---|---|\n")
    for e in by_fam[fam]:
        req = (e["request"] or "").replace("|", "\\|")
        resp = (e["response"] or "").replace("|", "\\|")
        md.write(f"| {e['msg_id']} | `{e['name']}` | {req} | {resp} |\n")
    md.write("\n")
md_path = os.path.join(OUT, "field_catalog_4.0.5136_t1152911.md")
io.open(md_path, "w", encoding="utf-8").write(md.getvalue())

print("entries:", len(entries))
print("csv:", csv_path)
print("md:", md_path)
print("families:", len(fam_count))
