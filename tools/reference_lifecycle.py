"""UNO-independent lifecycle controls for development reference measurements."""
import threading
import time


class OwnedReference:
    def __init__(self, process):
        self.process = process
        self.lock = threading.RLock()
        self.closed = False
        self.stopped = False
        self.errors = []
        self.stop_reasons = []
        self.result = None

    def record(self, phase, error):
        with self.lock:
            self.errors.append(dict(phase=phase, type=type(error).__name__, message=str(error)))

    def poll(self):
        with self.lock:
            return self.process.poll()

    def stop(self, reason):
        with self.lock:
            if self.closed or self.stopped:
                return
            self.stop_reasons.append(reason)
            try:
                self.process.terminate_tree()
                self.stopped = True
            except Exception as error:
                self.record("stop: " + reason, error)

    def wait(self, timeout_seconds):
        # Watchdogs may terminate the job while this waits. Handles remain owned until cleanup.
        return self.process.wait_tree(timeout_seconds)

    def cleanup(self, timeout_seconds):
        with self.lock:
            if self.closed:
                return self.result
            started = time.perf_counter()
            empty = False
            exit_code = None
            try:
                if not self.process.tree_empty():
                    self.stop("final cleanup")
                exit_code = self.process.wait_tree(timeout_seconds)
                empty = self.process.tree_empty()
                if not empty:
                    raise RuntimeError("Reference tree remains active after waiting")
            except Exception as error:
                self.record("wait for cleanup", error)
            finally:
                try:
                    self.process.close()
                except Exception as error:
                    self.record("close owned handles", error)
                self.closed = True
            self.result = dict(forced=self.stopped, stopReasons=list(self.stop_reasons), treeEmpty=empty,
                               serverExitCode=exit_code, errors=list(self.errors), timeoutSeconds=timeout_seconds,
                               elapsedMilliseconds=(time.perf_counter() - started) * 1000)
            return self.result


class Deadline:
    """Completion and expiry have one winner; join the watchdog before releasing ownership."""
    def __init__(self, owner, seconds, phase):
        self.owner, self.phase = owner, phase
        self.lock = threading.Lock()
        self.state = "active"
        self.timer = threading.Timer(seconds, self.expire)

    def expire(self):
        with self.lock:
            if self.state != "active":
                return
            self.state = "expired"
        self.owner.stop(self.phase + " timeout")

    def __enter__(self):
        self.timer.start()
        return self

    def __exit__(self, kind, error, traceback):
        with self.lock:
            expired = self.state == "expired"
            if not expired:
                self.state = "completed"
        self.timer.cancel()
        self.timer.join()
        if expired:
            raise TimeoutError(self.phase + " timed out") from error
        return False


def export_document(desktop, source, target, load_options, store_options, owner):
    document = desktop.loadComponentFromURL(source, "_blank", 0, load_options)
    if document is None:
        raise RuntimeError("Reference returned no loaded document")
    try:
        document.storeToURL(target, store_options)
    except BaseException:
        try:
            document.close(True)
        except Exception as error:
            owner.record("close after failed export", error)
        raise
    else:
        document.close(True)
