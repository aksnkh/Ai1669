"""Run after dotnet build. Python 3.11+ and websockets >= 13. No external API."""
import base64
import contextlib
from concurrent.futures import ThreadPoolExecutor
import http.server
import http.client
from urllib.parse import urlparse
import json
import os
from pathlib import Path
import socket
import struct
import subprocess
import threading
import tempfile
import time
import urllib.request
import uuid
from websockets.sync.server import serve
from websockets.exceptions import ConnectionClosed

ROOT = Path(__file__).resolve().parents[1]
script = [
    ("شهر", t) for t in ["تهران", "تهران و شیراز", "گیراد", None, "", ""]
] + [
    ("شهر", "تهران"), ("دستگاه", "نامفهوم"), ("دستگاه", "یخچال و لباسشویی"), ("دستگاه", "یخچالم خراب شده"),
    ("شهر", "بندر عباس"), ("دستگاه", "یخچال"),
    ("شهر", "تهران"), ("دستگاه", ""), ("دستگاه", "چی"), ("دستگاه", "گیراد"),
    ("شهر", "تهران"), ("دستگاه", "ماشین لباس شویی"),
    ("شهر", "تهران"), ("دستگاه", "یخ جال خراب شده"),
    ("شهر", "تهران"), ("دستگاه", "ضروری دارم"), ("دستگاه", "ذرشوی"), ("تأیید", "بله"),
    ("شهر", "تهران"), ("دستگاه", "زرفشویی"), ("تأیید", "نه ظرفشویی نیست"), ("دستگاه", "یخچال")
]
first_packet = threading.Event()
ready = threading.Event()
path_log = []
handoff = "برای ادامه شما رو به همکارم وصل می‌کنم."
goodbye = "خدا حافظ."
intros = ["بله، اجازه بدین بررسی کنم", "یه لحظه لطف می‌کنین"]
generated = []
transcripts = []
received_device_pcm = []


same_device = threading.Event()
parallel = threading.Event()
first_ready = threading.Event()
both_ready = threading.Event()
release_pair = threading.Event()
pair = threading.Barrier(2, timeout=5)


def parallel_turn(ws, audio):
    ws.send('{"type":"session.updated"}')
    message = json.loads(ws.recv(timeout=5))
    pcm = base64.b64decode(message["audio"])
    marker = struct.unpack_from("<h", pcm, 4)[0]
    assert marker in (601,602), marker
    if "دستگاه" in audio["transcription"]["prompt"]:
        text = "یخچال" if marker == 601 and not same_device.is_set() else "لباسشویی"
    else:
        text = "تهران" if marker == 601 else ("کرج" if same_device.is_set() else "بندرعباس")
        if marker == 601:
            first_ready.set()
        else:
            both_ready.set()
        assert release_pair.wait(5)
    # Both independent transcription sessions must overlap at each stage.
    pair.wait()
    for event in ("input_audio_buffer.speech_started", "input_audio_buffer.speech_stopped"):
        ws.send(json.dumps(dict(type=event, item_id="test")))
    ws.send(json.dumps(dict(type="conversation.item.input_audio_transcription.completed",
                            item_id="test", transcript=text)))


def realtime(ws):
    assert ws.request.path == "/v1/realtime?intent=transcription"
    assert ws.request.headers["Authorization"] == "Bearer mock"
    with contextlib.suppress(ConnectionClosed):
        for raw in ws:
            config = json.loads(raw)
            if config["type"] == "input_audio_buffer.append":
                continue
            if config["type"] == "input_audio_buffer.clear":
                ws.send('{"type":"input_audio_buffer.cleared"}')
                ws.send('{"type":"conversation.item.input_audio_transcription.completed","item_id":"old","transcript":"stale"}')
                continue
            realtime_turn(ws, config)
            if not parallel.is_set() and len(transcripts) == 2:
                return  # force reconnect between attempts on the second call


def realtime_turn(ws, config):
    assert config["type"] == "session.update"
    audio = config["session"]["audio"]["input"]
    assert audio["format"]["rate"] == 24000 and audio["transcription"]["language"] == "fa"
    if parallel.is_set():
        return parallel_turn(ws, audio)
    if len(transcripts) < len(script):
        assert script[len(transcripts)][0] in audio["transcription"]["prompt"]
    device = "دستگاه" in audio["transcription"]["prompt"]
    assert audio["turn_detection"]["threshold"] == (0.68 if 6 <= len(transcripts) < 10 else 0.5)
    assert audio["noise_reduction"]["type"] == "near_field"
    assert audio["turn_detection"]["prefix_padding_ms"] == (1000 if device else 800)
    assert audio["turn_detection"]["silence_duration_ms"] == (1100 if device else 700)
    if device and "تأیید" not in audio["transcription"]["prompt"]:
        assert "یخچال" in audio["transcription"]["prompt"] and "لباسشویی" in audio["transcription"]["prompt"]
    ws.send('{"type":"session.updated"}')
    if len(transcripts) == len(script):
        ready.set()
        with contextlib.suppress(ConnectionClosed):
            ws.recv(timeout=5)
        return
    data = json.loads(ws.recv(timeout=5))
    assert data["type"] == "input_audio_buffer.append"
    assert len(base64.b64decode(data["audio"])) == 960
    if len(transcripts) == 7:
        # A caller began answering before the last TTS packet.
        for _ in range(40):
            received_device_pcm.append(base64.b64decode(data["audio"]))
            if any(received_device_pcm[-1]):
                break
            data = json.loads(ws.recv(timeout=2))
        else:
            raise AssertionError("Lost speech onset during device prompt")
    if len(transcripts) == 11:
        until = time.monotonic() + 7.3
        while time.monotonic() < until:
            ws.recv(timeout=1)
    text = script[len(transcripts)][1]
    transcripts.append(text)
    if text is None:
        # No VAD events: timeout must cause a retry, not a city guess.
        with contextlib.suppress(ConnectionClosed):
            while True:
                ws.recv(timeout=10)
        return
    for event in ("input_audio_buffer.speech_started", "input_audio_buffer.speech_stopped"):
        ws.send(json.dumps(dict(type=event, item_id="test")))
    prefix = "conversation.item.input_audio_transcription."
    ws.send(json.dumps(dict(type=prefix+"delta", item_id="test", delta=text)))
    ws.send(json.dumps(dict(type=prefix+"completed", item_id="test", transcript=text)))


class Speech(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        raw = b""
        if self.headers.get("Transfer-Encoding") == "chunked":
            while size := int(self.rfile.readline(), 16):
                raw += self.rfile.read(size)
                self.rfile.read(2)
        else:
            raw = self.rfile.read(int(self.headers["Content-Length"]))
        if self.path == "/v1/audio/transcriptions":
            assert b"RIFF" in raw
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.end_headers()
            self.wfile.write(json.dumps({"text":"تهران"}).encode())
            return
        assert self.path == "/v1/audio/speech"
        args = json.loads(raw)
        assert args["voice"] in ("nova","shimmer","onyx")
        if "آچار" in args["input"]:
            self.send_response(200)
            self.end_headers()
            self.wfile.write(b"ID3" if args["response_format"]=="mp3" else struct.pack("<h", -4000)*480*4)
            return
        if args["response_format"]=="mp3":
            assert args["voice"]=="nova" and args["speed"]==1.18
        if args["input"] not in intros:
            path_log.append(args)
        self.send_response(200)
        self.send_header("Content-Type", "application/octet-stream")
        self.end_headers()
        if args["response_format"] == "mp3":
            self.wfile.write(b"ID3")
            return
        assert args["response_format"] == "pcm"
        if args["input"] in intros:
            generated.append(args["input"])
            self.wfile.write(struct.pack("<h", -4000) * 480 * 12)
            return
        if parallel.is_set():
            level = {"onyx": 4000, "shimmer": 6000}[args["voice"]]
            if same_device.is_set():
                assert args["voice"] == "onyx"
                # Encode the actual TTS text in PCM, independently of caller and voice.
                if "دستگاه شما چیه" in args["input"]:
                    level = 3000
                else:
                    assert "لباسشویی" in args["input"] and "نداریم" in args["input"]
                    assert ("تهران" in args["input"]) != ("کرج" in args["input"])
                    level = 4000 if "تهران" in args["input"] else 6000
                pair.wait()
            self.wfile.write(struct.pack("<h", level) * 480 * 20)
            return
        block = struct.pack("<h", 4000) * 480
        self.wfile.write(block[:151])
        self.wfile.write(block[151:])
        self.wfile.flush()
        time.sleep(.14)  # Only the first frame arrived in the initial burst
        self.wfile.write(block * 39)
        self.wfile.flush()
        # Do not finish the HTTP response until we receive audio on the telephone.
        assert first_packet.wait(4)
        first_packet.clear()
        time.sleep(.65)  # Simulated network stall during playback
        self.wfile.write(block * 9 + block[:480])


def exact(sock, count):
    data = b""
    while len(data) < count:
        part = sock.recv(count - len(data))
        assert part, "early disconnect"
        data += part
    return data


def call(turn_count, with_intro=False, welcome=False, tones=0, early=False, marker=0):
    with socket.create_connection(("127.0.0.1", 19092), timeout=6) as line:
        line.sendall(b"\x01\x00")
        call_id = bytes.fromhex("16690620")+uuid.uuid4().bytes[4:] if welcome else uuid.uuid4().bytes
        packet = b"\x10\x01\x40" + struct.pack("<h", marker) * 160
        line.sendall(b"\x10" + call_id + packet)
        done = threading.Event()

        def feed():
            while not done.wait(.02):
                try:
                    line.sendall(packet)
                except OSError:
                    break

        threading.Thread(target=feed, daemon=True).start()
        count = 0
        lead_frames = 0
        reply_frames = 20 if marker else 50
        greeting = 14 if welcome else 0
        gaps = []
        while True:
            kind, length = struct.unpack(">BH", exact(line, 3))
            if kind == 0:
                break
            assert kind == 16 and length == 320
            data = exact(line, length)
            if greeting and any(data):
                greeting -= 1
                continue
            samples = struct.unpack("<160h", data)
            if min(samples) < -1500 and max(samples) > 1500:
                tones -= 1
                continue
            if struct.unpack_from("<h", data, 318)[0] < 0:
                assert count == 0
                lead_frames += 1
                continue
            if any(data):
                if marker:
                    expected = 3000 if same_device.is_set() and count < 20 else {601:4000,602:6000}[marker]
                    assert abs(samples[-1] - expected) < 10, (marker,samples[-1])
                now = time.monotonic()
                if count % reply_frames == 0:
                    first_packet.set()
                else:
                    gaps.append(now - previous)
                previous = now
                count += 1
                if early and count == reply_frames - 2:
                    line.sendall(b"\x10\x01\x40" + struct.pack("<h", 1234) * 160)
        done.set()
        assert tones == 0, tones
        assert count == turn_count * reply_frames, count
        assert lead_frames == (12 if with_intro else 0)
        print("Max playback gap (ms):", round(max(gaps) * 1000))
        assert max(gaps) < .09, max(gaps)
    time.sleep(.25)
    return call_id.hex().upper()


def run():
    env = dict(os.environ, ASPNETCORE_ENVIRONMENT="Development",
               ConnectionStrings__Coverage="",
               OpenAI__ApiKey="mock", OpenAI__BaseUrl="http://127.0.0.1:15182/v1/",
               Streaming620__Enabled="true", Streaming620__Bind="127.0.0.1",
               Streaming620__Peer="127.0.0.1", Streaming620__Port="19092",
               Streaming620__MockEndpoint="ws://127.0.0.1:15183/v1/realtime?intent=transcription")
    url = "http://127.0.0.1:15181"
    with contextlib.ExitStack() as stack:
        env["Streaming620__InputDirectory"] = stack.enter_context(tempfile.TemporaryDirectory())
        env["Streaming620__IntroDirectory"] = stack.enter_context(tempfile.TemporaryDirectory())
        httpd = stack.enter_context(http.server.ThreadingHTTPServer(("127.0.0.1", 15182), Speech))
        ws = stack.enter_context(serve(realtime, "127.0.0.1", 15183))
        for server in (httpd, ws):
            threading.Thread(target=server.serve_forever, daemon=True).start()
            stack.callback(server.shutdown)
        project = ROOT / "src/CallCenter"
        proc = stack.enter_context(subprocess.Popen(
            ["dotnet", "bin/Debug/net8.0/CallCenter.dll", "--urls", url], cwd=project, env=env))
        stack.callback(proc.terminate)
        for _ in range(80):
            try:
                urllib.request.urlopen(url + "/dashboard/api/live", timeout=1).close()
                break
            except OSError:
                time.sleep(.1)
        else:
            raise RuntimeError("Server startup failed")
        with contextlib.closing(http.client.HTTPConnection(urlparse(url).netloc, timeout=3)) as client:
            for path, code in [("/dashboard",302),("/panel.js",404),("/panel.css",404)]:
                client.request("GET",path)
                response = client.getresponse()
                assert response.status == code, (path,response.status)
                if code == 302:
                    assert response.getheader("Location") == "http://127.0.0.1:4200/"
                response.read()
        def greetings_ready():
            with urllib.request.urlopen(url+"/dashboard/api/speakers") as res:
                return json.load(res)["greetingsReady"]
        assert not greetings_ready()
        def toggle(value):
            req = urllib.request.Request(url+"/dashboard/api/intros", json.dumps({"enabled": value}).encode(),
                {"Content-Type":"application/json","X-Dashboard":"1"}, method="PUT")
            with urllib.request.urlopen(req) as response:
                assert json.load(response)["enabled"] == value
        def dashboard(path, method="GET", data=None, expected=204):
            req = urllib.request.Request(url + "/dashboard/api/" + path,
                None if data is None else json.dumps(data).encode(),
                {"Content-Type": "application/json", "X-Dashboard": "1"}, method=method)
            try:
                with urllib.request.urlopen(req) as res:
                    if method == "GET":
                        return json.load(res)
                    assert res.status == expected
            except urllib.error.HTTPError as error:
                assert error.code == expected, (error.code, error.read())

        def city(name, active, ids):
            return dict(cityName=name, isActive=active, deviceIds=ids)

        def assignments():
            return {c["cityName"]: c["deviceIds"] for c in dashboard("city-coverage")["items"]}

        assert assignments() == {"بندرعباس": [], "تهران": [], "شیراز": []}
        for name in ("یخچال", "لباسشویی"):
            dashboard("devices", "POST", dict(name=name, active=True))
        dashboard("cities", "POST", city("کرج", True, [1, 2]))
        dashboard("cities", "POST", city("كرج", True, []), 409)
        dashboard("cities", "POST", city("بندر عباس", True, []), 409)
        dashboard("cities/2", "PUT", city("تهران", False, [1]))
        dashboard("cities/4", "PUT", city("کرج", True, [999]), 400)
        assert assignments()["کرج"] == [1, 2] and assignments()["تهران"] == [1]
        dashboard("cities/4", "PUT", city("رشت", True, [2]))
        assert assignments()["رشت"] == [2] and assignments()["تهران"] == [1]
        dashboard("devices/2", "DELETE")
        assert assignments()["رشت"] == []
        dashboard("cities/4", "DELETE")
        assert "رشت" not in assignments() and len(dashboard("devices")["items"]) == 1
        call(1)
        assert dashboard("live")[0]["status"] == "Inactive"
        dashboard("cities/2", "PUT", city("تهران", True, [1]))
        req = urllib.request.Request(url+"/dashboard/api/corrections",
            json.dumps(dict(heard="گیراد", cityId=3, inSentences=False)).encode(),
            {"Content-Type":"application/json","X-Dashboard":"1"}, method="POST")
        with urllib.request.urlopen(req) as res:
            assert res.status == 204
        dashboard("cities/3", "DELETE", expected=409)
        toggle(True)
        assert generated == intros
        with urllib.request.urlopen(url+"/dashboard/api/intros/0") as response:
            assert response.read()[:4] == b"RIFF"
        toggle(False)
        toggle(True)
        assert generated == intros
        def configure(voice, random=False, preview=False):
            req = urllib.request.Request(url+"/dashboard/api/speakers"+("/preview" if preview else ""),
                json.dumps(dict(voice=voice,speed=1.09,randomPerCall=random)).encode(),
                {"Content-Type":"application/json","X-Dashboard":"1"}, method="POST" if preview else "PUT")
            with urllib.request.urlopen(req) as res:
                assert res.read()==b"ID3" if preview else json.load(res)["voice"]==voice
        configure("shimmer",preview=True)
        configure("onyx")
        call(2, with_intro=True,welcome=True)
        assert all(x["voice"]=="onyx" and x["speed"]==1.09 for x in path_log[1:3])
        configure("nova",True)
        assert path_log[0]["input"].endswith(goodbye)
        assert all(closing not in path_log[1]["input"] for closing in (handoff, goodbye))
        assert path_log[2]["input"].endswith(goodbye)
        assert generated == intros * 4 and greetings_ready()
        call(3)
        assert len({x["voice"] for x in path_log[-3:]})==1
        assert len(transcripts) == 6 and len(path_log) == 6
        assert path_log[-1]["input"].endswith(goodbye)
        with urllib.request.urlopen(url+"/dashboard/api/live") as response:
            rows = json.load(response)
        assert [x["status"] for x in reversed(rows)] == [
            "Inactive", "MultipleCities", "Inactive", "NoSpeech", "NoSpeech", "NoSpeech"]
        assert rows[2]["firstAudio"] is None
        assert rows[5]["timing"]["connectMs"] is not None
        assert rows[0]["timing"]["reused"] and not rows[3]["timing"]["reused"]
        assert rows[0]["timing"]["connectMs"] is None
        for key in ("waitMs", "speechMs", "stopAtMs", "finalMs", "pcmMs", "setupMs"):
            assert rows[4]["timing"][key] >= 0
        assert rows[4]["timing"]["bufferMs"] >= 90
        assert rows[2]["timing"]["stopAtMs"] is None
        assert rows[3]["transcript"] == "گیراد" and rows[3]["correction"] == rows[3]["city"] == "شیراز"
        assert [x["intro"] for x in rows if x["intro"]] == [rows[4]["intro"]]
        assert rows[4]["intro"] in intros
        assert all(0 < x["maxGapMs"] < 90 for x in rows)
        assert all(x["firstAudio"] is not None for x in rows if x is not rows[2])
        dashboard("devices", "POST", dict(name="لباسشویی", active=False))
        dashboard("cities/2", "PUT", city("تهران", True, [1,3]))
        def capture_state():
            with urllib.request.urlopen(url+"/dashboard/api/live") as res:
                return res.headers["X-620-Recording"]
        normal = dashboard("input620")
        assert not normal["enabled"] and capture_state() == "off"
        profile = dict(enabled=True, gainDb=-2, threshold=0.68)
        dashboard("input620", "PUT", dict(profile, gainDb=12), 400)
        dashboard("input620", "PUT", dict(profile, threshold=0.99), 400)
        dashboard("input620", "PUT", profile, 200)
        assert dashboard("input620") == profile
        dashboard("sample620/city", "POST")
        assert capture_state()=="city"
        dashboard("sample620", "DELETE")
        assert capture_state()=="off"
        dashboard("sample620/device", "POST")
        assert capture_state()=="device"
        call(4, with_intro=True, tones=30, early=True)
        sid = capture_state()
        assert sid == dashboard("live")[2]["id"]
        sample_url = url+"/dashboard/api/sample620/"+sid
        def wav(track, rate):
            with urllib.request.urlopen(sample_url+"/"+track) as res:
                assert "no-store" in res.headers["Cache-Control"]
                data = res.read()
            assert data[:4]==b"RIFF" and struct.unpack_from("<I", data, 24)[0]==rate
            assert struct.unpack_from("<I", data, 40)[0]==len(data)-44
            return data[44:]
        raw = wav("raw",8000)
        sent = wav("sent",24000)
        assert struct.pack("<h",1234)*160 in raw and len(sent)==3*len(raw)
        assert sent.startswith(b"".join(received_device_pcm)) and any(sent)
        dashboard("sample620","DELETE")
        assert capture_state()=="off"
        try:
            urllib.request.urlopen(sample_url+"/raw")
            raise AssertionError("Deleted audio available")
        except urllib.error.HTTPError as error:
            assert error.code==404
        dashboard("input620","PUT",normal,200)
        rows = dashboard("live")[:4]
        assert [x["status"] for x in reversed(rows)] == [
            "AwaitingDevice", "UnknownDevice", "MultipleDevices", "Active"]
        assert "دستگاه شما چیه" in rows[-1]["reply"] and rows[-1]["intro"]
        assert all(x["city"] == "تهران" for x in rows)
        assert all(x["deviceTurn"] and not x["intro"] for x in rows[:-1])
        assert rows[0]["device"] == "یخچال" and "یخچال" in rows[0]["reply"]
        assert len({x["voice"] for x in path_log[-4:]}) == 1
        toggle(False)
        call(2, tones=10)
        result = dashboard("live")[0]
        assert (result["city"],result["device"],result["status"]) == ("بندرعباس","یخچال","Inactive")
        call(4, tones=30)
        result = dashboard("live")[0]
        assert result["status"] == "UnknownDevice" and not result["correction"]
        assert "دستگاه" in result["reply"] and result["reply"].endswith(goodbye)
        call(2, tones=10)
        result = dashboard("live")[0]
        assert result["device"] == "لباسشویی" and result["status"] == "Inactive"
        rule = dict(heard="یخ جال", deviceId=1, inSentences=False)
        dashboard("device-corrections", "POST", rule)
        dashboard("device-corrections", "POST", rule, 409)
        dashboard("device-corrections", "POST", dict(rule, heard="لباسشویی"), 400)
        dashboard("device-corrections/1", "PUT", dict(rule, inSentences=True))
        call(2, tones=10)
        result = dashboard("live")[0]
        assert result["transcript"]=="یخ جال خراب شده"
        assert result["correction"]==result["device"]=="یخچال" and result["status"]=="Active"
        dashboard("device-corrections/1", "DELETE")
        assert not dashboard("device-corrections")["items"]
        dashboard("devices", "POST", dict(name="ماشین ظرفشویی", active=True))
        dashboard("cities/2", "PUT", city("تهران", True, [1,3,4]))
        call(4, tones=30)
        rows = dashboard("live")[:4]
        assert [x["status"] for x in reversed(rows)] == ["AwaitingDevice","UnknownDevice","ConfirmDevice","Active"]
        assert rows[1]["transcript"]=="ذرشوی" and "ماشین ظرفشویی" in rows[1]["reply"]
        assert rows[0]["device"]=="ماشین ظرفشویی" and rows[0]["city"]=="تهران"
        call(4, tones=30)
        rows = dashboard("live")[:4]
        assert rows[2]["status"]=="ConfirmDevice" and rows[1]["status"]=="UnknownDevice"
        assert path_log[-1]["input"].endswith(handoff)
        assert rows[0]["device"]=="یخچال"
        with socket.create_connection(("127.0.0.1", 19092), timeout=5) as line:
            line.sendall(b"\x01\x00\x10" + uuid.uuid4().bytes)
            assert ready.wait(4)
            line.sendall(bytes(3))
        time.sleep(.3)
        with urllib.request.urlopen(url+"/dashboard/api/live") as response:
            assert json.load(response)[0]["stage"] == "قطع تماس"
        boundary = b"--test\r\n"
        body = (boundary + b'Content-Disposition: form-data; name="audio"; filename="call.wav"\r\n'
                + b'Content-Type: audio/wav\r\n\r\nRIFF' + b'\r\n--test--\r\n')
        req = urllib.request.Request(url+"/api/voice-coverage", body,
            {"Content-Type":"multipart/form-data; boundary=test"})
        with urllib.request.urlopen(req) as response:
            assert response.headers["X-Coverage-Status"] == "Active" and response.read() == b"ID3"
        configure("onyx")
        parallel.set()
        with ThreadPoolExecutor(2) as pool:
            first = pool.submit(call, 2, tones=10, marker=601)
            assert first_ready.wait(5)
            configure("shimmer")
            second = pool.submit(call, 2, tones=10, marker=602)
            assert both_ready.wait(5)
            with socket.create_connection(("127.0.0.1",19092),timeout=2) as third:
                with contextlib.suppress(ConnectionResetError):
                    assert third.recv(1) == b""
            release_pair.set()
            a, b = first.result(), second.result()
        rows = dashboard("live")[:4]
        for call_id, city, device, voice, status in [
            (a, "تهران", "یخچال", "onyx", "Active"),
            (b, "بندرعباس", "لباسشویی", "shimmer", "Inactive")
        ]:
            turns = [r for r in rows if r["callId"] == call_id]
            assert len(turns) == 2
            assert turns[0]["timing"]["reused"] and not turns[1]["timing"]["reused"]
            assert all(t["city"] == city and t["voice"] == voice for t in turns)
            assert turns[0]["device"] == device and turns[0]["status"] == status
            assert turns[1]["status"] == "AwaitingDevice"
            assert all(closing not in turns[1]["reply"] for closing in (handoff, goodbye))
            assert turns[0]["reply"].endswith(handoff if status == "Active" else goodbye)
            assert sum(turns[0]["reply"].count(c) for c in (handoff, goodbye)) == 1
        dashboard("cities/2", "PUT", dict(cityName="تهران", isActive=True, deviceIds=[1]))
        dashboard("cities", "POST", dict(cityName="کرج", isActive=True, deviceIds=[1]))
        configure("onyx")
        same_device.set()
        with ThreadPoolExecutor(2) as pool:
            for order in ((601, 602), (602, 601)):
                calls = {m: pool.submit(call, 2, tones=10, marker=m) for m in order}
                ids = {m: task.result() for m, task in calls.items()}
                rows = dashboard("live")[:4]
                assert len({r["replyAudioId"] for r in rows if r["deviceTurn"] and r["replyAudioId"]}) == 2
                assert len({r["replyAudioId"] for r in rows if not r["deviceTurn"]}) == 1
                for marker, name in [(601, "تهران"), (602, "کرج")]:
                    result, question = [r for r in rows if r["callId"] == ids[marker]]
                    assert question["transcript"] == question["city"] == result["city"] == name
                    assert result["device"] == "لباسشویی" and name in result["reply"]
                    assert result["status"] == "Inactive"
        print("Parallel calls, capacity, streaming 620 and existing MP3 route passed")


if __name__ == "__main__":
    run()
