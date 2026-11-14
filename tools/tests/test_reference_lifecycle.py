import importlib.util
import json
from pathlib import Path
import sys
import tempfile
import threading
import types
import unittest
from unittest import mock
from urllib.parse import urlsplit
from urllib.request import url2pathname

TOOLS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(TOOLS))
from reference_lifecycle import Deadline, OwnedReference

module_spec = importlib.util.spec_from_file_location("reference_resident", TOOLS / "reference-resident.py")
resident = importlib.util.module_from_spec(module_spec)
module_spec.loader.exec_module(resident)


class FakeProcess:
    def __init__(self):
        self.active = True
        self.exit_code = None
        self.stop_count = 0
        self.close_count = 0
        self.stopped = threading.Event()
        self.stop_failures = 0
        self.close_error = False

    def poll(self):
        return None if self.active else self.exit_code

    def tree_empty(self):
        return not self.active

    def terminate_tree(self):
        self.stop_count += 1
        self.stopped.set()
        if self.stop_failures:
            self.stop_failures -= 1
            raise OSError("stop failed")
        self.active, self.exit_code = False, 1

    def wait_tree(self, seconds):
        if self.active:
            raise TimeoutError("still active")
        return self.exit_code

    def close(self):
        self.close_count += 1
        self.active = False  # The native job also kills on final handle closure.
        if self.close_error:
            raise OSError("handle close failed")


class OwnershipTests(unittest.TestCase):
    def test_normal_exit_and_repeated_cleanup_do_not_request_termination(self):
        process = FakeProcess()
        process.active, process.exit_code = False, 0
        owner = OwnedReference(process)
        result = owner.cleanup(1)
        self.assertTrue(result["treeEmpty"])
        self.assertFalse(result["forced"])
        self.assertEqual([], result["errors"])
        self.assertIs(result, owner.cleanup(1))
        owner.stop("late callback")
        self.assertEqual((0, 1), (process.stop_count, process.close_count))

    def test_exit_between_timeout_and_handle_based_termination_is_harmless(self):
        process = FakeProcess()
        original = process.terminate_tree

        def exiting():
            process.active, process.exit_code = False, 0
            original()
        process.terminate_tree = exiting
        owner = OwnedReference(process)
        owner.stop("deadline")
        self.assertEqual([], owner.cleanup(1)["errors"])

    def test_failed_watchdog_stop_is_recorded_and_final_cleanup_retries(self):
        process = FakeProcess()
        process.stop_failures = 1
        owner = OwnedReference(process)
        owner.stop("deadline")
        result = owner.cleanup(1)
        self.assertTrue(result["treeEmpty"])
        self.assertEqual(2, process.stop_count)
        self.assertEqual(["stop: deadline"], [e["phase"] for e in result["errors"]])

    def test_wait_failure_still_closes_handles_and_remains_unqualified(self):
        process = FakeProcess()
        process.wait_tree = mock.Mock(side_effect=TimeoutError("wait failed"))
        result = OwnedReference(process).cleanup(1)
        self.assertFalse(result["treeEmpty"])
        self.assertEqual(1, process.close_count)
        self.assertEqual("wait for cleanup", result["errors"][0]["phase"])

    def test_stop_and_final_cleanup_cannot_close_handles_concurrently(self):
        process = FakeProcess()
        entered, release, cleanup_started = threading.Event(), threading.Event(), threading.Event()
        original = process.terminate_tree

        def held_stop():
            entered.set()
            if not release.wait(5):
                raise TimeoutError("test did not release stop")
            original()
        process.terminate_tree = held_stop
        owner = OwnedReference(process)
        stopper = threading.Thread(target=lambda: owner.stop("watchdog"))
        result = []

        def cleanup():
            cleanup_started.set()
            result.append(owner.cleanup(1))
        finisher = threading.Thread(target=cleanup)
        try:
            stopper.start()
            self.assertTrue(entered.wait(5))
            finisher.start()
            self.assertTrue(cleanup_started.wait(5))
            self.assertEqual(0, process.close_count)
        finally:
            release.set()
            stopper.join(5)
            finisher.join(5)
        self.assertFalse(stopper.is_alive() or finisher.is_alive())
        self.assertEqual((1, 1), (process.stop_count, process.close_count))
        self.assertTrue(result[0]["treeEmpty"])


class DeadlineTests(unittest.TestCase):
    def test_completion_wins_against_a_late_callback(self):
        process = FakeProcess()
        owner = OwnedReference(process)
        with Deadline(owner, 60, "conversion") as deadline:
            pass
        deadline.expire()
        self.assertEqual(0, process.stop_count)
        self.assertFalse(deadline.timer.is_alive())

    def test_original_failure_wins_when_completion_precedes_expiry(self):
        process = FakeProcess()
        error = ValueError("original UNO failure")
        with self.assertRaises(ValueError) as found:
            with Deadline(OwnedReference(process), 60, "conversion") as deadline:
                raise error
        self.assertIs(error, found.exception)
        deadline.expire()
        self.assertEqual(0, process.stop_count)

    def test_expiry_is_primary_and_retains_the_interrupted_UNO_error_as_cause(self):
        process = FakeProcess()
        owner = OwnedReference(process)
        with self.assertRaises(TimeoutError) as found:
            with Deadline(owner, 0.02, "conversion") as deadline:
                self.assertTrue(process.stopped.wait(5))
                raise ConnectionError("UNO disconnected")
        self.assertIsInstance(found.exception.__cause__, ConnectionError)
        self.assertFalse(deadline.timer.is_alive())
        self.assertEqual(1, process.stop_count)
        self.assertTrue(owner.cleanup(1)["treeEmpty"])


class FakeSession:
    def __init__(self, mode):
        self.mode = mode
        self.process = FakeProcess()
        self.process.close_error = mode in ["cleanup-close-error", "export-and-cleanup-error"]
        self.process.stop_failures = 1 if mode == "conversion-timeout-with-stop-error" else 0
        self.ServiceManager = self

    def load_uno(self):
        return types.SimpleNamespace(getComponentContext=lambda: self), types.SimpleNamespace, 4, 3

    def launch(self, arguments, log, environment):
        if self.mode == "launch-error":
            raise OSError("original launch failure")
        return self.process

    def createInstanceWithContext(self, name, context):
        return self

    def resolve(self, name):
        if self.mode == "startup-timeout":
            if not self.process.stopped.wait(5):
                raise AssertionError("watchdog did not stop startup")
            raise ConnectionError("startup disconnected")
        return self

    def loadComponentFromURL(self, source, name, flags, options):
        return None if self.mode == "no-document" else self

    def storeToURL(self, target, options):
        if self.mode in ["export-and-close-error", "export-and-cleanup-error", "export-and-report-error"]:
            raise ValueError("original export failure")
        if self.mode in ["conversion-timeout", "conversion-timeout-with-stop-error"]:
            if not self.process.stopped.wait(5):
                raise AssertionError("watchdog did not stop conversion")
            raise ConnectionError("conversion disconnected")
        Path(url2pathname(urlsplit(target).path)).write_bytes(b"test-only fake output")

    def close(self, ownership):
        if self.mode in ["close-error", "export-and-close-error"]:
            raise OSError("document close failed")

    def terminate(self):
        if self.mode == "shutdown-refused":
            return False
        if self.mode == "shutdown-timeout":
            if not self.process.stopped.wait(5):
                raise AssertionError("watchdog did not stop shutdown")
            raise ConnectionError("shutdown disconnected")
        self.process.active, self.process.exit_code = False, 0
        return True


class DriverTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="OdsOox-reference-tests-")
        self.directory = Path(self.temporary.name).resolve()
        self.assertEqual(Path(tempfile.gettempdir()).resolve(), self.directory.parent)
        self.addCleanup(self.temporary.cleanup)

    def execute(self, mode):
        session = FakeSession(mode)
        output = self.directory / mode
        specification = self.directory / (mode + ".json")
        spec = dict(output=str(output), soffice="test-only.exe", repeats=1,
                    timeoutSeconds=0.02 if mode in ["startup-timeout", "conversion-timeout", "conversion-timeout-with-stop-error"] else 5,
                    shutdownTimeoutSeconds=0.02 if mode == "shutdown-timeout" else 5,
                    dotnet="test-only-dotnet", checker="test-only-checker", inputs=str(self.directory),
                    cases=[dict(name="sample", source=str(self.directory / "sample.ods"), extension=".xlsx", filter="test-only filter")])
        specification.write_text(json.dumps(spec), encoding="utf-8")
        write_text = Path.write_text

        def save(path, *arguments, **keywords):
            if mode == "export-and-report-error" and path.name == "cleanup.json":
                raise OSError("cleanup report write failed")
            return write_text(path, *arguments, **keywords)
        def checker(*arguments, **keywords):
            if mode == "checker-error":
                raise resident.subprocess.CalledProcessError(1, ["test-only checker"])
        with mock.patch.object(resident, "load_uno", session.load_uno), mock.patch.object(resident, "WindowsReferenceProcess", session.launch), \
                mock.patch.object(resident.subprocess, "run", checker), mock.patch.object(resident.subprocess, "CREATE_NO_WINDOW", 0, create=True), \
                mock.patch.object(Path, "write_text", save):
            error = None
            try:
                resident.run(specification)
            except Exception as found:
                error = found
        return session, output, error

    def test_success_receipt_is_published_after_graceful_exit_and_cleanup(self):
        session, output, error = self.execute("success")
        self.assertIsNone(error)
        series = json.loads((output / "series.json").read_text(encoding="utf-8"))
        self.assertEqual(2, len(series["observations"]))
        self.assertEqual([True, False], [o["warmup"] for o in series["observations"]])
        self.assertEqual(5, series["shutdown"]["timeoutSeconds"])
        self.assertGreaterEqual(series["shutdown"]["elapsedMilliseconds"], 0)
        self.assertTrue(series["cleanup"]["treeEmpty"])
        self.assertEqual([], series["cleanup"]["errors"])
        self.assertEqual((0, 1), (session.process.stop_count, session.process.close_count))
        self.assertFalse((output / "failure.json").exists())

    def test_failed_close_cannot_replace_an_export_failure(self):
        session, output, error = self.execute("export-and-close-error")
        self.assertIsInstance(error, ValueError)
        self.assertEqual("original export failure", str(error))
        failure = json.loads((output / "failure.json").read_text(encoding="utf-8"))
        self.assertEqual("ValueError", failure["primary"]["type"])
        self.assertEqual("close after failed export", failure["cleanup"]["errors"][0]["phase"])
        self.assertEqual(1, session.process.close_count)
        self.assertFalse((output / "series.json").exists())

    def test_failed_handle_cleanup_cannot_replace_an_export_failure(self):
        _, output, error = self.execute("export-and-cleanup-error")
        self.assertIsInstance(error, ValueError)
        self.assertEqual("original export failure", str(error))
        failure = json.loads((output / "failure.json").read_text(encoding="utf-8"))
        self.assertEqual("close owned handles", failure["cleanup"]["errors"][0]["phase"])
        self.assertFalse((output / "series.json").exists())

    def test_failed_diagnostic_write_cannot_replace_an_export_failure(self):
        _, output, error = self.execute("export-and-report-error")
        self.assertIsInstance(error, ValueError)
        self.assertEqual("original export failure", str(error))
        self.assertTrue(any("cleanup report write failed" in note for note in error.__notes__))
        self.assertTrue((output / "failure.json").exists())
        self.assertFalse((output / "series.json").exists())

    def test_failed_watchdog_termination_does_not_replace_the_timeout(self):
        session, output, error = self.execute("conversion-timeout-with-stop-error")
        self.assertIsInstance(error, TimeoutError)
        self.assertIsInstance(error.__cause__, ConnectionError)
        failure = json.loads((output / "failure.json").read_text(encoding="utf-8"))
        self.assertTrue(failure["cleanup"]["treeEmpty"])
        self.assertEqual(2, session.process.stop_count)
        self.assertEqual("stop: Resident conversion timeout", failure["cleanup"]["errors"][0]["phase"])
        self.assertFalse((output / "series.json").exists())

    def test_failed_warmup_validation_stops_the_server_and_retains_its_output(self):
        session, output, error = self.execute("checker-error")
        self.assertIsInstance(error, resident.subprocess.CalledProcessError)
        failure = json.loads((output / "failure.json").read_text(encoding="utf-8"))
        self.assertTrue(failure["phase"].startswith("warmup validation"))
        self.assertTrue((output / "sample-0.xlsx").exists())
        self.assertTrue(failure["cleanup"]["treeEmpty"])
        self.assertEqual(1, session.process.stop_count)
        self.assertFalse((output / "series.json").exists())

    def test_failures_retain_diagnostics_and_never_publish_completed_series(self):
        for mode, kind, message in [("launch-error", OSError, "original launch"), ("close-error", OSError, "document close"),
                                    ("no-document", RuntimeError, "no loaded document"),
                                    ("shutdown-refused", RuntimeError, "refused termination"),
                                    ("cleanup-close-error", RuntimeError, "cleanup failed")]:
            with self.subTest(mode=mode):
                session, output, error = self.execute(mode)
                self.assertIsInstance(error, kind)
                self.assertIn(message, str(error))
                failure = json.loads((output / "failure.json").read_text(encoding="utf-8"))
                self.assertEqual(type(error).__name__, failure["primary"]["type"])
                self.assertFalse((output / "series.json").exists())
                if mode != "launch-error":
                    self.assertEqual(1, session.process.close_count)

    def test_startup_conversion_and_shutdown_are_each_watchdog_bounded(self):
        for mode in ["startup-timeout", "conversion-timeout", "shutdown-timeout"]:
            with self.subTest(mode=mode):
                session, output, error = self.execute(mode)
                self.assertIsInstance(error, TimeoutError)
                self.assertIsInstance(error.__cause__, ConnectionError)
                failure = json.loads((output / "failure.json").read_text(encoding="utf-8"))
                self.assertEqual("TimeoutError", failure["primary"]["type"])
                if mode == "shutdown-timeout":
                    self.assertGreater(failure["shutdown"]["elapsedMilliseconds"], 0)
                else:
                    self.assertIsNone(failure["shutdown"]["elapsedMilliseconds"])
                self.assertTrue(failure["cleanup"]["treeEmpty"])
                self.assertEqual((1, 1), (session.process.stop_count, session.process.close_count))
                self.assertFalse((output / "series.json").exists())


if __name__ == "__main__":
    unittest.main()
