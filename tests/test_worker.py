"""Process/JSON transport and on-disk EEPROM smoke test."""
import json
from pathlib import Path
import queue
import subprocess
import sys
import tempfile
import threading
import time
import unittest

ROOT = Path(__file__).resolve().parents[1]


class Worker:
    def __init__(self, data):
        self.process = subprocess.Popen([sys.executable, "-u", str(ROOT / "engine/worker.py"),
                                         "--root", str(ROOT), "--data-dir", str(data)],
                                        stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                        stderr=subprocess.PIPE, text=True, encoding="utf-8")
        self.messages = queue.Queue()

        def read():
            for line in self.process.stdout:
                self.messages.put(json.loads(line))

        threading.Thread(target=read, daemon=True).start()

    def send(self, **message):
        self.process.stdin.write(json.dumps(message) + "\n")
        self.process.stdin.flush()

    def until(self, predicate, seconds=20):
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            try:
                message = self.messages.get(timeout=0.2)
            except queue.Empty:
                if self.process.poll() is not None:
                    raise AssertionError(self.process.stderr.read())
                continue
            if message["type"] in ("fatal", "error"):
                raise AssertionError(message)
            if predicate(message):
                return message
        raise AssertionError("Worker response timeout")

    def close(self):
        if self.process.poll() is None:
            self.send(op="quit")
            try:
                self.process.wait(timeout=5)
            except subprocess.TimeoutExpired:
                self.process.kill()
                self.process.wait()
        self.process.stdin.close()
        self.process.stdout.close()
        self.process.stderr.close()


class WorkerTests(unittest.TestCase):
    def test_json_execution_and_persistent_eeprom(self):
        with tempfile.TemporaryDirectory() as data:
            worker = Worker(data)
            try:
                ready = worker.until(lambda m: m["type"] == "ready")
                self.assertEqual(ready["firmware"], "0.4.0")
                worker.send(op="command", text="$40=0")
                worker.send(op="load", text="M100\nG1X1F1000\nM30")
                worker.send(op="start")
                result = worker.until(lambda m: m["type"] == "state" and m["finished"])
                self.assertEqual((result["x"], result["stitches"], result["trims"]), (1, 1, 1))
            finally:
                worker.close()
            self.assertEqual((Path(data) / "eeprom.bin").stat().st_size, 1024)
            worker = Worker(data)
            try:
                result = worker.until(lambda m: m["type"] == "state")
                self.assertEqual(result["settings"]["40"], 0)
            finally:
                worker.close()


if __name__ == "__main__":
    unittest.main()
