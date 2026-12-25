#!/usr/bin/env python3
"""Minimal stdlib client for the couchlinkd WebSocket protocol.

Usage:
  python couchlink_ctl.py '{"cmd":"get_state"}'
  python couchlink_ctl.py --wait 5 '{"cmd":"start_session","recipe":"potato-please-coop4"}'
  python couchlink_ctl.py --listen 20
"""
import base64
import hashlib
import json
import os
import socket
import struct
import sys
import time


def state_dir():
    env = os.environ.get("COUCHLINK_STATE_DIR")
    if env:
        return env
    return os.path.join(os.environ.get("LOCALAPPDATA", ""), "Couchlink")


class WS:
    def __init__(self, host, port):
        self.sock = socket.create_connection((host, port), timeout=10)
        key = base64.b64encode(os.urandom(16)).decode()
        req = (
            f"GET / HTTP/1.1\r\nHost: {host}:{port}\r\nUpgrade: websocket\r\n"
            f"Connection: Upgrade\r\nSec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\n\r\n"
        )
        self.sock.sendall(req.encode())
        buf = b""
        while b"\r\n\r\n" not in buf:
            buf += self.sock.recv(4096)
        head, rest = buf.split(b"\r\n\r\n", 1)
        if b"101" not in head.split(b"\r\n")[0]:
            raise RuntimeError("handshake failed: " + head.decode(errors="replace"))
        self.buf = rest

    def send(self, obj):
        data = json.dumps(obj, ensure_ascii=False).encode("utf-8")
        hdr = bytearray([0x81])
        n = len(data)
        if n < 126:
            hdr.append(0x80 | n)
        elif n < 65536:
            hdr.append(0x80 | 126)
            hdr += struct.pack(">H", n)
        else:
            hdr.append(0x80 | 127)
            hdr += struct.pack(">Q", n)
        mask = os.urandom(4)
        hdr += mask
        self.sock.sendall(bytes(hdr) + bytes(b ^ mask[i % 4] for i, b in enumerate(data)))

    def _read(self, n):
        while len(self.buf) < n:
            chunk = self.sock.recv(65536)
            if not chunk:
                raise EOFError("socket closed")
            self.buf += chunk
        out, self.buf = self.buf[:n], self.buf[n:]
        return out

    def recv(self, timeout=None):
        if timeout is not None:
            self.sock.settimeout(timeout)
        while True:
            b1, b2 = self._read(2)
            opcode = b1 & 0x0F
            masked = b2 & 0x80
            n = b2 & 0x7F
            if n == 126:
                n = struct.unpack(">H", self._read(2))[0]
            elif n == 127:
                n = struct.unpack(">Q", self._read(8))[0]
            mask = self._read(4) if masked else None
            payload = self._read(n)
            if mask:
                payload = bytes(b ^ mask[i % 4] for i, b in enumerate(payload))
            if opcode == 0x8:
                raise EOFError("close frame")
            if opcode == 0x9:
                continue
            if opcode == 0x1:
                return json.loads(payload.decode("utf-8"))


def connect():
    d = state_dir()
    with open(os.path.join(d, "daemon.json"), encoding="utf-8") as f:
        info = json.load(f)
    ws = WS("127.0.0.1", info["port"])
    ws.send({"id": 0, "cmd": "hello", "token": info["token"], "client": "couchlink-ctl 1.0"})
    return ws


def main():
    args = sys.argv[1:]
    wait = 0.0
    listen = 0.0
    filter_events = None
    cmds = []
    i = 0
    while i < len(args):
        if args[i] == "--wait":
            wait = float(args[i + 1]); i += 2
        elif args[i] == "--listen":
            listen = float(args[i + 1]); i += 2
        elif args[i] == "--filter":
            filter_events = args[i + 1]; i += 2
        else:
            # Accept either JSON or a simple "cmd key=value ..." form (avoids PowerShell quote mangling).
            a = args[i]; i += 1
            if a.startswith("{"):
                cmds.append(json.loads(a))
            elif a.startswith("@"):
                with open(a[1:], encoding="utf-8") as f:
                    cmds.append(json.load(f))
            else:
                parts = a.split()
                c = {"cmd": parts[0]}
                for p in parts[1:]:
                    k, _, v = p.partition("=")
                    if v in ("true", "false"):
                        c[k] = (v == "true")
                    elif v.isdigit():
                        c[k] = int(v)
                    else:
                        c[k] = v
                cmds.append(c)
    ws = connect()
    # drain the initial state event
    ws.send({"id": 1, "cmd": "get_state"})
    cid = 2
    pending = {0, 1}
    start = time.time()
    for cmd in cmds:
        cmd = dict(cmd)
        cmd["id"] = cid
        ws.send(cmd)
        pending.add(cid)
        cid += 1
    last_reply = time.time()
    while True:
        timeout = 0.5
        try:
            msg = ws.recv(timeout=timeout)
        except socket.timeout:
            msg = None
        except EOFError:
            break
        now = time.time()
        if msg is not None:
            if "id" in msg:
                if msg["id"] in pending:
                    pending.discard(msg["id"])
                    print(json.dumps(msg, ensure_ascii=False), flush=True)
                    last_reply = now
            else:
                if listen and (filter_events is None or msg.get("event") == filter_events):
                    print(json.dumps(msg, ensure_ascii=False), flush=True)
        if not pending and now - last_reply >= max(wait, 0.3):
            if not listen:
                break
        if listen and now - start >= listen:
            break


if __name__ == "__main__":
    main()
