"""Read the Android event fixtures. Python 3.9+, standard library only."""
import argparse
from collections import Counter
import json
from pathlib import Path
import struct


HEADER = struct.pack("<IHHIIII", 0xA1B2C3D4, 2, 4, 0, 0, 65535, 147)
FIELDS = {
    "march": [{0, 1, 2}],
    "exit": [{26004, 26005}, {0, 1, 2}],
    "start": [{1001, 1002, 1101}, {2, 3}],
    "state": [range(1, 1000), range(1, 1000)],
    "weather": [range(1, 6)],
    "boss_action": [{616918, 616919}],
    "request": [{26018, 26022, 26024, 26026, 26042, 26068}],
    "protection": [{1, 2}],
    "passive_consumed": [],
    "transfer": [],
    "result": [],
}
KINDS = {141, 142, 143, 144, 145, 146, 147, 148, 150, 151, 152, 159, 191, 193, 401, 404, 405}


def valid(event):
    if not isinstance(event, list) or not event or not isinstance(event[0], str):
        return False
    tag, *args = event
    if tag == "loot":
        if len(args) != 2 or type(args[0]) is not int or args[0] not in KINDS:
            return False
        stacks = args[1]
        if not isinstance(stacks, list) or not 1 <= len(stacks) <= 20:
            return False
        for row in stacks:
            if not isinstance(row, list) or len(row) != 3 or not all(type(n) is int for n in row):
                return False
            item, rank, count = row
            if not (3000000 <= item < 3200000 or 306000000 <= item < 307000000):
                return False
            if not 1 <= rank <= 6 or not 1 <= count <= 200:
                return False
        return True
    fields = FIELDS.get(tag)
    return fields is not None and len(args) == len(fields) and all(
        type(value) is int and value in allowed for value, allowed in zip(args, fields)
    )


def read_events(path):
    with path.open("rb") as f:
        if f.read(24) != HEADER:
            raise ValueError(f"{path.name} requires the event-only USER0 header")
        index = 0
        while header := f.read(16):
            seconds, micros, length, original = struct.unpack("<IIII", header)
            if (seconds, micros) != (0, index) or length != original or not 0 < length < 2048:
                raise ValueError(f"Unexpected packet header at index {index}")
            raw = f.read(length)
            event = json.loads(raw.decode("ascii"))
            if len(raw) != length or not valid(event) or json.dumps(event, separators=(",", ":")).encode() != raw:
                raise ValueError(f"Unexpected event at index {index}")
            yield event
            index += 1


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("paths", type=Path, nargs="*")
    parser.add_argument("--dump", action="store_true", help="print one JSON event per line")
    args = parser.parse_args()
    for path in args.paths or sorted(Path(__file__).parent.glob("android-??.pcap")):
        counts = Counter()
        for event in read_events(path):
            counts[event[0]] += 1
            if args.dump:
                print(json.dumps(event, separators=(",", ":")))
        if not args.dump:
            print(path.name, sum(counts.values()), dict(counts))
