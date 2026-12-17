"""GPIO CW receiver compatible with the KEYER_RCV UDP protocol."""
import json
from pathlib import Path
import re
import select
import signal
import socket
import sys
import time

from cw import Receiver, codes


def elements(symbol, wpm):
    unit = 1.2 / wpm
    if symbol == "_":
        yield False, 4 * unit
        return
    raw = symbol[0] in "!~"
    pattern = symbol[1:] if raw else codes[symbol]
    for index, mark in enumerate(pattern):
        yield True, unit * (1 if mark == "." else 3)
        final = index == len(pattern) - 1
        yield False, unit * (3 if final and symbol[0] != "~" else 1)


def run(sock, receiver, set_key):
    stopping = False
    pulses = None
    deadline = None

    def stop_service(*_):
        nonlocal stopping
        stopping = True

    signal.signal(signal.SIGTERM, stop_service)
    signal.signal(signal.SIGINT, stop_service)
    set_key(False)
    try:
        while not stopping:
            now = time.monotonic()
            if pulses is None and receiver.queue:
                pulses = iter(elements(*receiver.queue.pop(0)))
                deadline = now
            if pulses is not None and now >= deadline:
                step = next(pulses, None)
                if step is None:
                    set_key(False)
                    pulses = deadline = None
                    continue
                level, duration = step
                set_key(level)
                deadline = time.monotonic() + duration

            timeout = 0.1 if deadline is None else max(0, deadline - time.monotonic())
            if not select.select([sock], [], [], min(0.1, timeout))[0]:
                continue
            data, peer = sock.recvfrom(97)
            if len(data) > 96:
                continue
            if data.split() == [receiver.token, b"STOP"]:
                set_key(False)
                pulses = deadline = None
                receiver.queue.clear()
                reply = "STOPPED"
            else:
                reply = receiver.handle(data, int(pulses is not None))
            if reply:
                sock.sendto(reply.encode("ascii"), peer)
    finally:
        set_key(False)


def main():
    with open(sys.argv[1], encoding="utf-8-sig") as file:
        config = json.load(file)
    remote_config = config.get("remoteConfig")
    if remote_config:
        path = Path(sys.argv[1]).resolve().parent / remote_config
        with path.open(encoding="utf-8-sig") as file:
            token = json.load(file)["code"]
    else:
        token = config["token"]
    if re.fullmatch(r"[A-Za-z0-9_-]{8,48}", token) is None:
        raise ValueError("Invalid keyer token")
    address = config["bind"]
    if address == "0.0.0.0":
        raise ValueError("Bind the keyer to a specific IPv4 address")
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
        sock.bind((address, config.get("port", 7373)))
        if config.get("dryRun", True):
            print("CW keyer listening in dry-run mode", flush=True)
            run(sock, Receiver(token), lambda level: None)
            return
        import gpiod
        from gpiod.line import Direction, Value

        line = config.get("gpio", 17)
        settings = gpiod.LineSettings(direction=Direction.OUTPUT, output_value=Value.INACTIVE)
        with gpiod.request_lines(config.get("chip", "/dev/gpiochip0"),
                                 consumer="raspremote-keyer", config={line: settings}) as output:
            print(f"CW keyer listening on {sock.getsockname()}, GPIO {line}", flush=True)
            run(sock, Receiver(token),
                lambda level: output.set_value(line, Value.ACTIVE if level else Value.INACTIVE))


if __name__ == "__main__":
    main()

