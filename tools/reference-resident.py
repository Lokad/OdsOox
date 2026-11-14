"""Development-only UNO driver, run with the pinned reference distribution's Python.

The parent validates inputs, identities and outputs. This driver measures synchronous
load/export/close through a unique local named pipe, with one untimed warmup per case.
"""
from pathlib import Path
import json
import os
import subprocess
import sys
import time
import traceback
import uuid

from reference_lifecycle import Deadline, OwnedReference, export_document
from windows_reference_process import WindowsReferenceProcess


def load_uno():
    import uno
    from com.sun.star.beans import PropertyValue
    from com.sun.star.document.MacroExecMode import NEVER_EXECUTE
    from com.sun.star.document.UpdateDocMode import NO_UPDATE
    return uno, PropertyValue, NEVER_EXECUTE, NO_UPDATE


def run(specification_path):
    spec = json.loads(Path(specification_path).read_text(encoding="utf-8-sig"))
    for name in ["timeoutSeconds", "shutdownTimeoutSeconds"]:
        if isinstance(spec[name], bool) or not isinstance(spec[name], (int, float)) or not 0 < spec[name] < float("inf"):
            raise ValueError(name + " must be a positive finite number")
    uno, property_type, never_execute, no_update = load_uno()

    def property_value(name, value):
        result = property_type()
        result.Name, result.Value = name, value
        return result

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
    owner = None
    primary = None
    shutdown_elapsed = None
    phase = "launch"
    with (output / "server.log").open("wb") as log:
        try:
            owner = OwnedReference(WindowsReferenceProcess(arguments, log, dict(os.environ, LANG="en_US.UTF-8", TZ="UTC")))
            phase = "startup"
            with Deadline(owner, spec["timeoutSeconds"], "Resident startup"):
                local = uno.getComponentContext()
                resolver = local.ServiceManager.createInstanceWithContext("com.sun.star.bridge.UnoUrlResolver", local)
                while True:
                    try:
                        context = resolver.resolve("uno:pipe,name=" + pipe + ";urp;StarOffice.ComponentContext")
                        break
                    except Exception:
                        if owner.poll() is not None:
                            raise
                        time.sleep(0.05)
                desktop = context.ServiceManager.createInstanceWithContext("com.sun.star.frame.Desktop", context)
            load_options = tuple(property_value(n, v) for n, v in [("Hidden", True), ("ReadOnly", True),
                                 ("MacroExecutionMode", never_execute), ("UpdateDocMode", no_update)])
            for case in spec["cases"]:
                store_options = (property_value("FilterName", case["filter"]), property_value("Overwrite", False))
                for iteration in range(spec["repeats"] + 1):
                    target = output / (case["name"] + "-" + str(iteration) + case["extension"])
                    phase = "conversion: " + case["name"] + " / " + str(iteration)
                    with Deadline(owner, spec["timeoutSeconds"], "Resident conversion"):
                        started = time.perf_counter()
                        export_document(desktop, Path(case["source"]).as_uri(), target.as_uri(), load_options, store_options, owner)
                        elapsed = (time.perf_counter() - started) * 1000
                    observations.append(dict(scenario=case["name"], iteration=iteration, warmup=iteration == 0,
                                             target=target.name, elapsedMilliseconds=elapsed,
                                             outputBytes=target.stat().st_size))
                    if iteration == 0:
                        phase = "warmup validation: " + case["name"]
                        # Qualify this UNO import/export policy before collecting samples.
                        subprocess.run([spec["dotnet"], spec["checker"], "compare-output", spec["inputs"],
                                        case["name"], str(target), str(target) + ".intent.json"],
                                       check=True, timeout=spec["timeoutSeconds"], stdout=log,
                                       stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW)
                    (output / "progress.json").write_text(json.dumps(observations, indent=2) + "\n", encoding="utf-8")
            phase = "shutdown"
            started = time.perf_counter()
            try:
                with Deadline(owner, spec["shutdownTimeoutSeconds"], "Resident shutdown"):
                    if not desktop.terminate():
                        raise RuntimeError("Reference refused termination")
                    if owner.wait(spec["shutdownTimeoutSeconds"]) != 0:
                        raise RuntimeError("Reference server failed")
            finally:
                shutdown_elapsed = (time.perf_counter() - started) * 1000
        except BaseException as error:
            primary = error
        finally:
            cleanup = owner.cleanup(spec["shutdownTimeoutSeconds"]) if owner is not None else None
    if primary is None and cleanup["errors"]:
        primary = RuntimeError("Reference cleanup failed; see cleanup.json")
    reports = {"cleanup.json": cleanup}
    if primary is not None:
        reports["failure.json"] = dict(phase=phase, primary=dict(type=type(primary).__name__, message=str(primary)),
                                       traceback="".join(traceback.format_exception(primary)), cleanup=cleanup,
                                       shutdown=dict(timeoutSeconds=spec["shutdownTimeoutSeconds"], elapsedMilliseconds=shutdown_elapsed),
                                       observations=observations)
    for name, report in reports.items():
        try:
            (output / name).write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
        except Exception as error:
            if primary is None:
                raise
            primary.add_note("Could not save " + name + ": " + str(error))
    if primary is not None:
        raise primary
    (output / "series.json").write_text(json.dumps(dict(
        observations=observations, repeats=spec["repeats"], warmupsPerScenario=1,
        scope="synchronous UNO loadComponentFromURL, storeToURL and document close; server/client startup, timeout setup, hashing, validation and server shutdown excluded",
        filterOptions=dict(Hidden=True, ReadOnly=True, MacroExecutionMode=never_execute, UpdateDocMode=no_update),
        serverExitCode=cleanup["serverExitCode"], pipe=pipe, cleanup=cleanup,
        shutdown=dict(timeoutSeconds=spec["shutdownTimeoutSeconds"], elapsedMilliseconds=shutdown_elapsed),
        memory="Reference allocation/retained-heap counters are unavailable; no comparison with managed native counters is implied."
    ), indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    run(sys.argv[1])
