"""Device-free checks of the local speech protocol and interruption paths."""
import base64
import io
import queue
import threading
import unittest
from unittest.mock import Mock, patch

from voice import worker


class VoiceTests(unittest.TestCase):
    def test_voice_language(self):
        self.assertEqual(worker.language("if_sara"), "it")
        self.assertEqual(worker.language("af_heart"), "en-us")
        for name in ("unknown", "im_nicola", "am_michael"):  # Lucy speaks only with female voices.
            with self.assertRaises(ValueError):
                worker.language(name)

    def test_cancel_before_microphone(self):
        cancel = threading.Event()
        cancel.set()
        device = Mock()
        with patch.dict("sys.modules", sounddevice=device), patch.object(worker, "load_recognizer"):
            worker.listen(cancel, "1")
        device.InputStream.assert_not_called()

    def test_new_request_and_eof(self):
        requests = queue.Queue()
        with patch.object(worker, "requests", requests), patch.object(worker, "current", None), \
                patch("sys.stdin", io.StringIO("1 listen\n2 listen\nstop\n")):
            worker.read_commands()
        for i in ("1", "2"):
            event, fields = requests.get_nowait()
            self.assertTrue(event.is_set())
            self.assertEqual(fields, [i, "listen"])
        self.assertIsNone(requests.get_nowait())

    def test_interrupt_stops_playback_and_reuses_capture(self):
        device, vad, speaker = Mock(), Mock(), Mock()
        vad.is_speech_detected.return_value = True
        speaker.create.return_value = ([0.1], 24000)
        mic = device.InputStream.return_value
        mic.read.return_value = (MockBlock(), False)
        cancel = threading.Event()
        with patch.dict("sys.modules", sounddevice=device), patch.object(worker, "load_recognizer"), \
                patch.object(worker, "load_speaker", return_value=speaker), \
                patch.object(worker, "detector", return_value=vad), patch.object(worker, "emit"), \
                patch.object(worker, "listen") as listen:
            worker.speak(cancel, "3", "af_heart", base64.b64encode(b"Hi"), True)
            listen.assert_called_once_with(cancel, "3", vad, mic)
            device.stop.assert_called()
            mic.close.assert_called_once()

    def test_speaking_keeps_mic_closed_by_default(self):
        device, speaker = Mock(), Mock()
        device.get_stream.return_value.active = False
        speaker.create.return_value = ([0.1], 24000)
        with patch.dict("sys.modules", sounddevice=device), patch.object(worker, "emit") as emit, \
                patch.object(worker, "load_speaker", return_value=speaker):
            worker.speak(threading.Event(), "4", "if_sara", base64.b64encode(b"Ciao"), False)
            device.InputStream.assert_not_called()
            emit.assert_called_with("4", "done")


class MockBlock:
    def __getitem__(self, _):
        return [0.1]
