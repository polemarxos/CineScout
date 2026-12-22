"""A stand-in for a TV with Chromecast, for the automatic check.

It announces itself in the network, speaks the Cast protocol as far as a player needs it,
loads the video like a TV would and writes what happened to a file.
Needs: pip install zeroconf cryptography
"""
import datetime, json, os, re, socket, ssl, struct, sys, tempfile, threading, time, urllib.request
from cryptography import x509
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import rsa
from cryptography.x509.oid import NameOID
from zeroconf import ServiceBrowser, ServiceInfo, Zeroconf

report = sys.argv[1]
log = []


def note(t):
    t = time.strftime("%H:%M:%S ") + t
    log.append(t)
    print(t, flush=True)
    with open(report, "w") as f:
        f.write("\n".join(log) + "\n")


def varint(n):
    out = b""
    while True:
        b = n & 127
        n >>= 7
        out += bytes([b | (128 if n else 0)])
        if not n:
            return out


def pack(src, dst, ns, text):
    m = b"\x08\x00"
    for i, v in ((2, src), (3, dst), (4, ns)):
        v = v.encode()
        m += bytes([i << 3 | 2]) + varint(len(v)) + v
    if isinstance(text, bytes):
        m += b"\x28\x01\x3a" + varint(len(text)) + text
    else:
        v = text.encode()
        m += b"\x28\x00\x32" + varint(len(v)) + v
    return struct.pack(">I", len(m)) + m


def unpack(m):
    r, i = {}, 0

    def num(i):
        n = s = 0
        while True:
            b = m[i]
            i += 1
            n |= (b & 127) << s
            s += 7
            if not b & 128:
                return n, i

    while i < len(m):
        k, i = num(i)
        n, i = num(i)
        if k & 7 == 2:
            r[k >> 3] = m[i:i + n]
            i += n
        else:
            r[k >> 3] = n
    return r


def exact(s, n):
    b = b""
    while len(b) < n:
        d = s.recv(n - len(b))
        if not d:
            raise EOFError
        b += d
    return b


class Tv:
    def __init__(self, s):
        self.s, self.lock, self.state, self.began = s, threading.Lock(), "IDLE", 0

    def send(self, dst, ns, o):
        with self.lock:
            self.s.sendall(pack("receiver-0" if "receiver" in ns or "heartbeat" in ns or "deviceauth" in ns else "web-1", dst, ns, json.dumps(o)))

    def media(self, rid):
        t = time.time() - self.began if self.state == "PLAYING" else 0
        return {"type": "MEDIA_STATUS", "requestId": rid, "status": [{"mediaSessionId": 1, "playbackRate": 1, "playerState": self.state, "currentTime": t, "supportedMediaCommands": 15, "volume": {"level": 1, "muted": False}}]}

    def pull(self, url, dst, ns):
        try:
            note("load " + url)
            # An emulator can only be reached through a port of this computer.
            r = urllib.request.urlopen(re.sub(r"//[^:/]+", "//" + os.environ["CAST_FROM"], url) if "CAST_FROM" in os.environ else url, timeout=30)
            first = r.read(65536)
            note("video %s %s bytes head=%s" % (r.headers.get("Content-Type"), len(first), first[:12].hex()))
            self.state, self.began = "PLAYING", time.time()
            self.send(dst, ns, self.media(0))
            total = len(first)
            while True:
                d = r.read(65536)
                if not d:
                    break
                total += len(d)
            note("end of video after %d bytes" % total)
        except Exception as e:
            note("load failed %r" % e)

    def run(self):
        app = {"appId": "CC1AD845", "displayName": "Default Media Receiver", "sessionId": "s1", "transportId": "web-1", "statusText": "", "namespaces": [{"name": "urn:x-cast:com.google.cast.media"}]}
        launched = False
        while True:
            m = unpack(exact(self.s, struct.unpack(">I", exact(self.s, 4))[0]))
            src, ns = m[2].decode(), m[4].decode()
            if ns.endswith("deviceauth"):
                note("auth asked")
                with self.lock:
                    # an answer with an empty certificate: the player only wants to see that there is one
                    self.s.sendall(pack("receiver-0", src, ns, b"\x12\x06\x0a\x01x\x12\x01x"))
                continue
            o = json.loads(m[6])
            t, rid = o.get("type"), o.get("requestId", 0)
            if t not in ("PING", "PONG"):
                note("got %s to %s" % (t, m[3].decode()))
            if t == "PING":
                self.send(src, ns, {"type": "PONG"})
            elif t in ("GET_STATUS", "LAUNCH", "SET_VOLUME") and ns.endswith("receiver"):
                launched = launched or t == "LAUNCH"
                if t == "LAUNCH":
                    note("launch " + o.get("appId", ""))
                self.send(src, ns, {"type": "RECEIVER_STATUS", "requestId": rid, "status": {"applications": [app] if launched else [], "volume": {"level": 1, "muted": False}}})
            elif t == "LOAD":
                note("title " + str(o["media"].get("metadata", {}).get("title")) + " type " + o["media"].get("contentType", ""))
                self.state = "BUFFERING"
                self.send(src, ns, self.media(rid))
                threading.Thread(target=self.pull, args=(o["media"]["contentId"], src, ns), daemon=True).start()
            elif t in ("GET_STATUS", "PLAY", "PAUSE", "STOP", "SEEK"):
                if t != "GET_STATUS":
                    note(t.lower())
                self.state = {"PAUSE": "PAUSED", "STOP": "IDLE", "PLAY": "PLAYING"}.get(t, self.state)
                self.send(src, ns, self.media(rid))


def certificate():
    k = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    n = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, "fake-tv")])
    now = datetime.datetime(2024, 1, 1)
    c = x509.CertificateBuilder().subject_name(n).issuer_name(n).public_key(k.public_key()).serial_number(7).not_valid_before(now).not_valid_after(now + datetime.timedelta(days=9000)).sign(k, hashes.SHA256())
    f = os.path.join(tempfile.mkdtemp(), "c.pem")
    with open(f, "wb") as o:
        o.write(k.private_bytes(serialization.Encoding.PEM, serialization.PrivateFormat.TraditionalOpenSSL, serialization.NoEncryption()) + c.public_bytes(serialization.Encoding.PEM))
    return f


probe = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
probe.connect(("8.8.8.8", 53))
ip = probe.getsockname()[0]
ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
ctx.load_cert_chain(certificate())
srv = socket.create_server(("0.0.0.0", 8009))
info = ServiceInfo("_googlecast._tcp.local.", "Fake-TV-1._googlecast._tcp.local.", addresses=[socket.inet_aton(ip)], port=8009, server="fake-tv.local.",
                   properties={"id": "0123456789abcdef0123456789abcdef", "md": "Chromecast", "fn": "Living room", "ca": "4101", "ve": "05", "st": "0"})
zc = Zeroconf(interfaces=[ip])
zc.register_service(info)
note("ready at " + ip)


class Seen:
    def add_service(self, z, t, n):
        note("seen in the network: " + n)

    def update_service(self, *a):
        pass

    remove_service = update_service


ServiceBrowser(Zeroconf(), "_googlecast._tcp.local.", Seen())


def serve(c):
    try:
        Tv(ctx.wrap_socket(c, server_side=True)).run()
    except (EOFError, OSError) as e:
        note("closed")


while True:
    c, a = srv.accept()
    threading.Thread(target=serve, args=(c,), daemon=True).start()
