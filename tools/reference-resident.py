"""Development-only UNO driver, run with the pinned reference distribution's Python.

The parent validates inputs, identities and outputs. This driver measures synchronous
load/export/close through a unique local named pipe, with one untimed warmup per case.
"""
from pathlib import Path
import json
import os
import subprocess
import sys
import threading
import time
import uuid

import uno
from com.sun.star.beans import PropertyValue
from com.sun.star.document.MacroExecMode import NEVER_EXECUTE
from com.sun.star.document.UpdateDocMode import NO_UPDATE


def property_value(name, value):
    result = PropertyValue()
    result.Name = name
    result.Value = value
    return result


def run(specification_path):
    spec = json.loads(Path(specification_path).read_text(encoding="utf-8-sig"))
    output = Path(spec["output"])
    output.mkdir(parents=True, exist_ok=False)
    profile = output / "profile"
    (profile / "user").mkdir(parents=True)
    (profile / "user/registrymodifications.xcu").write_text(
        '<?xml version="1.0" encoding="UTF-8"?>'
        '<oor:items xmlns:oor="http://openoffice.org/2001/registry">'
        '<item oor:path="/org.openoffice.Setup/L10N"><prop oor:name="ooLocale" oor:op="fuse">'
        '<value>en-US</value></prop></item></oor:items>', encoding="utf-8")
    pipe = "OdsOox_" + uuid.uuid4().hex
    arguments = [spec["soffice"], "-env:UserInstallation=" + profile.as_uri() + "/",
                 "-env:UILocale=en-US", "--headless", "--nologo", "--nodefault", "--norestore",
                 "--accept=pipe,name=" + pipe + ";urp;StarOffice.ComponentContext"]
    observations = []
    desktop = None
    with (output / "server.log").open("wb") as log:
        server = subprocess.Popen(arguments, stdout=log, stderr=subprocess.STDOUT,
                                  env=dict(os.environ, LANG="en_US.UTF-8", TZ="UTC"),
                                  creationflags=subprocess.CREATE_NO_WINDOW)

        def kill_owned_tree():
            # Popen retains the original process handle. Never search for or stop other
            # office instances; the unique profile/pipe prevents forwarding to one.
            if server.poll() is None:
                subprocess.run(["taskkill", "/PID", str(server.pid), "/T", "/F"],
                               stdout=log, stderr=subprocess.STDOUT, check=True,
                               creationflags=subprocess.CREATE_NO_WINDOW)

        try:
            local = uno.getComponentContext()
            resolver = local.ServiceManager.createInstanceWithContext("com.sun.star.bridge.UnoUrlResolver", local)
            deadline = time.monotonic() + spec["timeoutSeconds"]
            while True:
                try:
                    context = resolver.resolve("uno:pipe,name=" + pipe + ";urp;StarOffice.ComponentContext")
                    break
                except Exception:
                    if server.poll() is not None or time.monotonic() >= deadline:
                        raise
                    time.sleep(0.05)
            desktop = context.ServiceManager.createInstanceWithContext("com.sun.star.frame.Desktop", context)
            for case in spec["cases"]:
                for iteration in range(spec["repeats"] + 1):
                    target = output / (case["name"] + "-" + str(iteration) + case["extension"])
                    expired = threading.Event()

                    def timeout():
                        expired.set()
                        kill_owned_tree()

                    timer = threading.Timer(spec["timeoutSeconds"], timeout)
                    timer.start()
                    try:
                        started = time.perf_counter()
                        document = desktop.loadComponentFromURL(Path(case["source"]).as_uri(), "_blank", 0,
                            tuple(property_value(n, v) for n, v in [("Hidden", True), ("ReadOnly", True),
                                  ("MacroExecutionMode", NEVER_EXECUTE), ("UpdateDocMode", NO_UPDATE)]))
                        if document is None:
                            raise RuntimeError("Reference returned no loaded document")
                        try:
                            document.storeToURL(target.as_uri(), (property_value("FilterName", case["filter"]),
                                                                property_value("Overwrite", False)))
                        finally:
                            document.close(True)
                        elapsed = (time.perf_counter() - started) * 1000
                    finally:
                        timer.cancel()
                        timer.join()
                    if expired.is_set():
                        raise TimeoutError("Resident conversion timed out")
                    observations.append(dict(scenario=case["name"], iteration=iteration, warmup=iteration == 0,
                                             target=target.name, elapsedMilliseconds=elapsed,
                                             outputBytes=target.stat().st_size))
                    if iteration == 0:
                        # Qualify this UNO import/export policy before collecting samples.
                        subprocess.run([spec["dotnet"], spec["checker"], "compare-output", spec["inputs"],
                                        case["name"], str(target), str(target) + ".intent.json"],
                                       check=True, timeout=spec["timeoutSeconds"], stdout=log,
                                       stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW)
                    (output / "progress.json").write_text(json.dumps(observations, indent=2) + "\n", encoding="utf-8")
            if not desktop.terminate():
                raise RuntimeError("Reference refused termination")
            server.wait(timeout=15)
            if server.returncode != 0:
                raise RuntimeError("Reference server failed")
            (output / "series.json").write_text(json.dumps(dict(
                observations=observations, repeats=spec["repeats"], warmupsPerScenario=1,
                scope="synchronous UNO loadComponentFromURL, storeToURL and document close; server/client startup, timeout setup, hashing and validation excluded",
                filterOptions=dict(Hidden=True, ReadOnly=True, MacroExecutionMode=NEVER_EXECUTE, UpdateDocMode=NO_UPDATE),
                serverExitCode=server.returncode, pipe=pipe,
                memory="Reference allocation/retained-heap counters are unavailable; no comparison with managed native counters is implied."
            ), indent=2) + "\n", encoding="utf-8")
        finally:
            if server.poll() is None:
                kill_owned_tree()
                server.wait(timeout=15)


if __name__ == "__main__":
    run(sys.argv[1])
