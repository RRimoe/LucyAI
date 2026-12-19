"""Local speech engine. One worker consumes requests, stdin cancels stale audio."""
import base64
import importlib.util
import json
import math
import os
from pathlib import Path
import queue
import re
import sys
import threading
import time

ROOT = Path(__file__).resolve().parents[1] / "models"
os.environ.setdefault("OMP_NUM_THREADS", "2")
current = None
requests = queue.Queue()
speaker = recognizer = brain = reader = None


def emit(ticket, message):
    print(f"{ticket} {message}", flush=True)


def read_commands():
    global current
    for line in sys.stdin:
        fields = line.strip().split()
        if current:
            current.set()
        if not fields or fields[0] == "stop":
            continue
        current = threading.Event()
        requests.put((current, fields))
    if current:
        current.set()
    requests.put(None)


def load_speaker():
    global speaker
    if speaker is None:
        from kokoro_onnx import Kokoro
        speaker = Kokoro(str(ROOT / "kokoro-v1.0.onnx"), str(ROOT / "voices-v1.0.bin"))
    return speaker


def load_recognizer():
    global recognizer
    if recognizer is None:
        import sherpa_onnx
        p = ROOT / "parakeet"
        recognizer = sherpa_onnx.OfflineRecognizer.from_transducer(
            encoder=str(p / "encoder.int8.onnx"), decoder=str(p / "decoder.int8.onnx"),
            joiner=str(p / "joiner.int8.onnx"), tokens=str(p / "tokens.txt"),
            model_type="nemo_transducer", num_threads=3)
    return recognizer


def detector():
    import sherpa_onnx
    config = sherpa_onnx.VadModelConfig()
    config.silero_vad.model = str(ROOT / "silero_vad.onnx")
    config.silero_vad.min_silence_duration = 0.48
    config.silero_vad.min_speech_duration = 0.16
    config.sample_rate = 16000
    return sherpa_onnx.VoiceActivityDetector(config, buffer_size_in_seconds=12)


def transcribe(asr, samples):
    stream = asr.create_stream()
    stream.accept_waveform(16000, samples)
    asr.decode_stream(stream)
    return stream.result.text.strip()


def listen(cancel, ticket, vad=None, microphone=None):
    import sounddevice as sd
    asr = load_recognizer()
    if cancel.is_set():
        return
    if vad is None:
        vad = detector()
        microphone = sd.InputStream(samplerate=16000, channels=1, dtype="float32", blocksize=512)
        with microphone:
            samples = capture(cancel, ticket, vad, microphone)
    else:
        samples = capture(cancel, ticket, vad, microphone)
        microphone.stop()
    if cancel.is_set():
        return
    if samples is None:
        return emit(ticket, "silence")
    emit(ticket, "thinking")
    result = transcribe(asr, samples)
    if not cancel.is_set():
        emit(ticket, "text " + base64.b64encode(result.encode()).decode() if result else "silence")


def capture(cancel, ticket, vad, microphone):
    emit(ticket, "listening")
    end = time.monotonic() + 8
    while not cancel.is_set() and time.monotonic() < end:
        audio, _ = microphone.read(512)
        vad.accept_waveform(audio[:, 0])
        if not vad.empty():
            return vad.front.samples
    if not cancel.is_set() and vad.is_speech_detected():
        vad.flush()
        if not vad.empty():
            return vad.front.samples


def language(voice):
    if voice == "if_sara":
        return "it"
    if voice == "af_heart":
        return "en-us"
    raise ValueError("Unsupported voice")


def speak(cancel, ticket, voice, encoded, interrupt):
    import sounddevice as sd
    text = base64.b64decode(encoded).decode("utf-8")
    tts = load_speaker()
    if interrupt:
        load_recognizer()
    if cancel.is_set():
        return
    for sentence in re.split(r"(?<=[.!?])\s+", text):
        if not sentence or cancel.is_set():
            continue
        audio, rate = tts.create(sentence, voice=voice, speed=1.0, lang=language(voice))
        if cancel.is_set():
            return
        vad = detector() if interrupt else None
        mic = None
        try:
            if interrupt:
                mic = sd.InputStream(samplerate=16000, channels=1, dtype="float32", blocksize=512)
                mic.start()
            emit(ticket, "duplex" if interrupt else "speaking")
            sd.play(audio, rate)
            while sd.get_stream().active:
                if cancel.is_set():
                    return
                if mic is None:
                    cancel.wait(.025)
                else:
                    block, _ = mic.read(512)
                    vad.accept_waveform(block[:, 0])
                    if vad.is_speech_detected():
                        sd.stop()
                        return listen(cancel, ticket, vad, mic)
        finally:
            sd.stop()
            if mic is not None:
                mic.close()
    emit(ticket, "done")


def planner():
    """Optional brain.py, loaded by path: isolated mode (-I) keeps voice/ off sys.path."""
    global brain
    if brain is None:
        spec = importlib.util.spec_from_file_location("lucy_brain", Path(__file__).with_name("brain.py"))
        brain = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(brain)
    return brain


def brain_status(module, cancel, ticket):
    """1.0 external brain: "brain external-failed" as soon as it fails (the desktop may start the local model
    for the fallback and tells the user once), "brain external" when it answered. Nothing for the local model.
    1.0.1: "brain eta <seconds>" before a plan, so the desktop's watchdog waits as long as the plan may take.
    1.1: "brain escalated" when the local model was unsure or stuck and the external brain is asked."""
    if hasattr(module, "on_status"):
        module.on_status = lambda state: None if cancel.is_set() or state == "external" else emit(ticket, "brain " + state)
    if hasattr(module, "on_eta"):
        module.on_eta = lambda seconds: None if cancel.is_set() else emit(ticket, "brain eta %d" % max(1, min(600, math.ceil(seconds))))


def brain_used(module, cancel, ticket):
    if not cancel.is_set() and getattr(module, "last_brain", None) == "external":
        emit(ticket, "brain external")


PLAN_REASONS = ("no-model", "timeout", "invalid", "server", "busy", "cancelled")


def think(cancel, ticket, encoded):
    """Replies "plan <base64 json>" or "plan-none <reason>", reason one of PLAN_REASONS."""
    module = None
    try:
        module = planner()
        brain_status(module, cancel, ticket)
        result = module.plan(json.loads(base64.b64decode(encoded).decode("utf-8")))
    except Exception:
        result = None
    if cancel.is_set():
        return  # The desktop moved on: it ignores this ticket ("cancelled" is its own name for it).
    brain_used(module, cancel, ticket)
    if result:
        emit(ticket, "plan " + base64.b64encode(json.dumps(result).encode()).decode())
    else:
        reason = getattr(module, "last_reason", None)
        emit(ticket, "plan-none " + (reason if reason in PLAN_REASONS else "invalid"))


COMPOSE_REASONS = ("no-model", "invalid", "timeout", "refused")


def compose(cancel, ticket, encoded):
    """Background writing: replies "composed <base64 json>" or "compose-none <reason>". Content is never logged."""
    try:
        request = json.loads(base64.b64decode(encoded, validate=True).decode("utf-8"))
    except Exception:
        request = None
    try:
        result, reason = planner().compose(request) if isinstance(request, dict) else (None, "invalid")
    except Exception:
        result, reason = None, "invalid"
    if cancel.is_set():
        return
    if result:
        emit(ticket, "composed " + base64.b64encode(json.dumps(result).encode()).decode())
    else:
        emit(ticket, "compose-none " + (reason if reason in COMPOSE_REASONS else "invalid"))


def compose_once():
    """`worker.py --compose`: one "<ticket> compose <base64>" line on stdin, one reply line, then exit.

    The desktop runs background writing in its own process so it never cancels listening or speaking.
    """
    fields = sys.stdin.readline().split()
    if len(fields) == 3 and fields[1] == "compose":
        compose(threading.Event(), fields[0], fields[2])
    elif fields:
        emit(fields[0], "compose-none invalid")


# 1.2 web: `worker.py --web` answers one "<ticket> web <base64 json>" line with "web <base64 json>" or
# "web-none <reason>", then exits, like --compose: its own process, so it never stops listening or speaking.
# The desktop sends it only when the user turned on web search. Queries, URLs and pages are never logged.
WEB_REASONS = ("invalid", "blocked", "network", "no-results", "empty")


def web_once():
    fields = sys.stdin.readline().split()
    if len(fields) != 3 or fields[1] != "web":
        if fields:
            emit(fields[0], "web-none invalid")
        return
    try:
        request = json.loads(base64.b64decode(fields[2], validate=True).decode("utf-8"))
        spec = importlib.util.spec_from_file_location("lucy_web", Path(__file__).with_name("web.py"))
        web = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(web)
        try:
            module = planner()
        except Exception:
            module = None
        result, reason = web.run(request, brain=module)
    except Exception:
        result, reason = None, "invalid"
    if result is not None:
        emit(fields[0], "web " + base64.b64encode(json.dumps(result).encode()).decode())
    else:
        emit(fields[0], "web-none " + (reason if reason in WEB_REASONS else "invalid"))


def warm_once(lang):
    """`worker.py --warm it|en`: loads the local model and caches the mission instructions, then exits.
    The desktop runs it in its own process when the user is about to ask (chat opened, Ctrl+Alt+V)."""
    try:
        planner().warm("en" if lang == "en" else "it")
    except Exception:
        pass


def ocr_module():
    """Optional ocr.py, loaded by path like brain.py."""
    global reader
    if reader is None:
        spec = importlib.util.spec_from_file_location("lucy_ocr", Path(__file__).with_name("ocr.py"))
        reader = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(reader)
    return reader


def capture_request(encoded):
    """{"png": path, "lang": "it"|"en", ...} from the desktop, and the PNG bytes.

    The capture file is deleted as soon as it is read, also when it is refused or anything fails.
    """
    request = json.loads(base64.b64decode(encoded).decode("utf-8"))
    if not isinstance(request, dict) or not isinstance(request.get("png"), str):
        raise ValueError("bad request")
    try:
        return request, ocr_module().consume(request["png"])
    except OSError:
        raise ValueError("capture unreadable")


def read_text(cancel, ticket, encoded):
    """OCR fallback: replies "ocr <base64 json {"lines": [...]}>" or "ocr-none". Text is never logged."""
    try:
        request, data = capture_request(encoded)
        lines = ocr_module().recognize(data, "en" if request.get("lang") == "en" else "it")
    except Exception:
        lines = None
    if cancel.is_set():
        return
    if lines is None:
        emit(ticket, "ocr-none")
    else:
        emit(ticket, "ocr " + base64.b64encode(json.dumps({"lines": lines}).encode()).decode())


def see(cancel, ticket, encoded):
    """Optional vision: replies "seen <base64 json {"say": ...}>" or "seen-none"."""
    module = None
    try:
        request, data = capture_request(encoded)
        module = planner()
        brain_status(module, cancel, ticket)
        say = module.describe(data, request.get("lang"), request.get("question"))
    except Exception:
        say = None
    if cancel.is_set():
        return
    brain_used(module, cancel, ticket)
    if say:
        emit(ticket, "seen " + base64.b64encode(json.dumps({"say": say}).encode()).decode())
    else:
        emit(ticket, "seen-none")


def probe(cancel, ticket, encoded):
    """The external brain dialog's Test button: replies "probe ok" or "probe-none <reason code>".
    The request carries the key the user typed: it is never echoed, logged or stored here."""
    try:
        result = planner().probe(json.loads(base64.b64decode(encoded).decode("utf-8")))
    except Exception:
        result = "server"
    if not cancel.is_set():
        emit(ticket, "probe ok" if result == "ok" else "probe-none " + (result if re.fullmatch(r"[a-z]{1,12}", str(result)) else "server"))


def check():
    import numpy as np
    import sounddevice
    tts = load_speaker()
    asr = load_recognizer()
    for voice in ["if_sara", "af_heart"]:
        phrase = "Ciao Lucy, che cosa sto indicando?" if language(voice) == "it" else "Hello Lucy, what am I pointing at?"
        audio, rate = tts.create(phrase, voice=voice, speed=1.0, lang=language(voice))
        if len(audio) < rate * .6 or not np.isfinite(audio).all():
            raise ValueError("Sintesi non valida")
        # In-memory loopback: exercise all three models without opening a device.
        data = np.interp(np.arange(0, len(audio), rate / 16000), np.arange(len(audio)), audio)
        vad = detector()
        samples = np.pad(data.astype(np.float32), (4096, 16000))
        for i in range(0, len(samples) - 511, 512):
            vad.accept_waveform(samples[i:i+512])
        if vad.empty():
            raise ValueError("Silero non ha rilevato la voce")
        result = transcribe(asr, vad.front.samples)
        print(voice, "->", result, flush=True)
        if not result:
            raise ValueError("Trascrizione vuota")
    (ROOT / "ready").write_text("0.5", encoding="ascii")


def serve():
    threading.Thread(target=read_commands, daemon=True).start()
    while True:
        work = requests.get()
        if work is None:
            return
        cancel, fields = work
        if cancel.is_set():
            continue
        ticket, command, *args = fields
        try:
            if command == "listen":
                listen(cancel, ticket)
            elif command == "think":
                think(cancel, ticket, args[0])
            elif command == "read":
                read_text(cancel, ticket, args[0])
            elif command == "see":
                see(cancel, ticket, args[0])
            elif command == "compose":
                compose(cancel, ticket, args[0])
            elif command == "probe":
                probe(cancel, ticket, args[0])
            else:
                speak(cancel, ticket, args[0], args[1], command == "duplex")
        except Exception as error:
            if not cancel.is_set():
                emit(ticket, "error " + type(error).__name__)


if __name__ == "__main__":
    if "--check" in sys.argv:
        check()
    elif "--compose" in sys.argv:
        compose_once()
    elif "--web" in sys.argv:  # 1.2 web
        web_once()
    elif "--warm" in sys.argv:
        warm_once(sys.argv[-1])
    else:
        serve()
