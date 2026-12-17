"""Read-only station check. No tuning, audio negotiation or keying."""
import base64
import json
import socket
import sys
from pathlib import Path

root = Path("/etc/raspremote")
cfg = json.loads((root / "remote.json").read_text())
key = json.loads((root / "keyer.json").read_text())


def query(op):
    with socket.create_connection((cfg["bind"], cfg["port"]), timeout=4) as sock:
        sock.sendall((json.dumps(dict(token=cfg["code"], op=op)) + "\n").encode())
        with sock.makefile("rb") as stream:
            reply = json.loads(stream.readline(65536))
        if not reply.get("ok"):
            raise ValueError("Request rejected")
        return reply["data"]


def cat():
    state = query("state")
    print("CAT", state["power"], state["aHz"], state["bHz"], "BK-IN", state["breakIn"])
    return state["online"]


def spectrum():
    frame = query("spectrum")
    if not frame:
        return False
    count = len(base64.b64decode(frame["levels"], validate=True))
    print("RF", count, "bins", frame["receivedUtc"])
    return count == 850


def ping():
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
        sock.settimeout(2)
        sock.connect((key["bind"], key["port"]))
        sock.send((cfg["code"] + " PING").encode("ascii"))
        reply = sock.recv(96)
        print("GPIO service", "dryRun", key.get("dryRun", True))
        return reply.startswith(b"PONG ")


failed = False
for test in (cat, spectrum, ping):
    try:
        if test():
            print(test.__name__, "OK")
            continue
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(test.__name__, type(error).__name__)
    failed = True
    print(test.__name__, "CHECK")
sys.exit(int(failed))
