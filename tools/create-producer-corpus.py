"""Save original MIT-licensed content with the pinned Windows LibreOffice producer.

Run with that distribution's Python: create-producer-corpus.py <soffice.com> <MSI> <new-directory>.
No saved package is rewritten. Profiles, process logs and a qualified manifest stay in the output.
"""
from contextlib import contextmanager
from pathlib import Path
import hashlib
import json
import os
import sys
import time
import uuid
import xml.etree.ElementTree as ET
import zipfile

from reference_lifecycle import Deadline, OwnedReference
from windows_reference_process import WindowsReferenceProcess


ROWS = (("Item", "Quantity", "Price", "Total"), ("Widgets 世界", 3, 12.5, "=B2*C2"),
        ("Gadgets", 2, 4.25, "=B3*C3"), (None, None, None, "=SUM(D2:D3)"))
NOTE = "Purchase note\nDeliver three widgets 世界.\nKeep the quoted price: 12.50.\n"


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def run(soffice, distribution, output):
    import uno
    from com.sun.star.beans import PropertyValue
    from com.sun.star.document.MacroExecMode import NEVER_EXECUTE
    from com.sun.star.text.ControlCharacter import PARAGRAPH_BREAK

    pin = json.loads((Path(__file__).resolve().parent.parent / "tests/fixtures/reference-pin.json").read_text(encoding="utf-8"))
    if sha(soffice).upper() != pin["executableSha256"] or sha(distribution).upper() != pin["distributionSha256"]:
        raise ValueError("The producer must match the executable and distribution pins")
    output.mkdir(parents=True, exist_ok=False)
    profile = output / "profile"
    (profile / "user").mkdir(parents=True)
    (profile / "user/registrymodifications.xcu").write_text(
        '<?xml version="1.0" encoding="UTF-8"?><oor:items xmlns:oor="http://openoffice.org/2001/registry">'
        '<item oor:path="/org.openoffice.Setup/L10N"><prop oor:name="ooLocale" oor:op="fuse">'
        '<value>en-US</value></prop></item></oor:items>', encoding="utf-8")
    pipe = "OdsOox_producer_" + uuid.uuid4().hex
    arguments = [str(soffice), "-env:UserInstallation=" + profile.as_uri() + "/", "-env:UILocale=en-US",
                 "--headless", "--nologo", "--nodefault", "--norestore",
                 "--accept=pipe,name=" + pipe + ";urp;StarOffice.ComponentContext"]
    owner = None
    primary = None
    cases = []

    def prop(name, value):
        item = PropertyValue()
        item.Name, item.Value = name, value
        return item

    @contextmanager
    def document(url, options):
        loaded = desktop.loadComponentFromURL(url, "_blank", 0, options)
        if loaded is None:
            raise RuntimeError("Producer returned no document")
        try:
            yield loaded
        except BaseException:
            try:
                loaded.close(True)
            except Exception as error:
                owner.record("close after failed authoring/readback", error)
            raise
        else:
            loaded.close(True)

    with (output / "server.log").open("wb") as log:
        try:
            owner = OwnedReference(WindowsReferenceProcess(arguments, log, dict(os.environ, LANG="en_US.UTF-8", TZ="UTC")))
            with Deadline(owner, 60, "Producer startup and saves"):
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
                manager = context.ServiceManager
                desktop = manager.createInstanceWithContext("com.sun.star.frame.Desktop", context)
                provider = manager.createInstanceWithContext("com.sun.star.configuration.ConfigurationProvider", context)
                save_options = provider.createInstanceWithArguments("com.sun.star.configuration.ConfigurationUpdateAccess",
                    (prop("nodepath", "/org.openoffice.Office.Common/Save/ODF"),))
                default_version = save_options.getPropertyValue("DefaultVersion")
                for mode, version in [("default", None), ("odf13", 11)]:
                    if version is not None:
                        # LibreOffice's persisted 1.3 Extended choice, not a package edit.
                        save_options.setPropertyValue("DefaultVersion", version)
                        save_options.commitChanges()
                    for family, factory, extension, filter_name in [("calc", "scalc", ".ods", "calc8"), ("writer", "swriter", ".odt", "writer8")]:
                        target = output / (family + "-" + mode + extension)
                        with document("private:factory/" + factory, (prop("Hidden", True), prop("MacroExecutionMode", NEVER_EXECUTE))) as doc:
                            doc.DocumentProperties.Author = "Lokad.OdsOox contributors"
                            doc.DocumentProperties.Title = "Producer corpus " + factory
                            doc.DocumentProperties.Description = "Original project-authored content, MIT license."
                            if family == "calc":
                                sheet = doc.Sheets.getByIndex(0)
                                sheet.Name = "Orders"
                                for row, values in enumerate(ROWS):
                                    for column, value in enumerate(values):
                                        cell = sheet.getCellByPosition(column, row)
                                        if isinstance(value, str) and value.startswith("="):
                                            cell.Formula = value
                                        elif isinstance(value, str):
                                            cell.String = value
                                        elif value is not None:
                                            cell.Value = value
                                sheet.getCellRangeByName("A1:D1").CharWeight = 150.0
                                doc.calculateAll()
                            else:
                                cursor = doc.Text.createTextCursor()
                                for line in NOTE.splitlines():
                                    doc.Text.insertString(cursor, line, False)
                                    doc.Text.insertControlCharacter(cursor, PARAGRAPH_BREAK, False)
                                cursor.gotoStart(False)
                                cursor.gotoEndOfParagraph(True)
                                cursor.CharWeight = 150.0
                            doc.storeAsURL(target.as_uri(), (prop("FilterName", filter_name), prop("Overwrite", False)))
                        # Reopen the exact saved bytes read-only; never store the readback.
                        saved_hash = sha(target)
                        with document(target.as_uri(), (prop("Hidden", True), prop("ReadOnly", True), prop("MacroExecutionMode", NEVER_EXECUTE))) as doc:
                            if family == "calc":
                                sheet = doc.Sheets.getByIndex(0)
                                readback = {"sheet": sheet.Name, "values": [sheet.getCellRangeByName(address).Value for address in ["D2", "D3", "D4"]]}
                                if readback != {"sheet": "Orders", "values": [37.5, 8.5, 46.0]}:
                                    raise RuntimeError("Saved spreadsheet readback differs from authored values")
                            else:
                                paragraphs = []
                                enumeration = doc.Text.createEnumeration()
                                while enumeration.hasMoreElements():
                                    paragraphs.append(enumeration.nextElement().getString())
                                readback = {"paragraphs": paragraphs}
                                if paragraphs != NOTE.split("\n"):
                                    raise RuntimeError("Saved document readback differs from authored text")
                        if saved_hash != sha(target):
                            raise RuntimeError("Readback modified the saved package")
                        with zipfile.ZipFile(target) as package:
                            content = ET.fromstring(package.read("content.xml"))
                            parts = [{"name": entry.filename, "bytes": entry.file_size, "sha256": hashlib.sha256(package.read(entry)).hexdigest()}
                                     for entry in package.infolist()]
                        cases.append(dict(source=target.name, family=family, saveMode=mode,
                            odfVersion=content.get("{urn:oasis:names:tc:opendocument:xmlns:office:1.0}version"),
                            filter=filter_name, sha256=saved_hash, bytes=target.stat().st_size,
                            intent="calc-orders" if family == "calc" else "writer-note", parts=parts, readback=readback))
            with Deadline(owner, 15, "Producer shutdown"):
                if not desktop.terminate() or owner.wait(15) != 0:
                    raise RuntimeError("Producer shutdown failed")
        except BaseException as error:
            primary = error
        finally:
            cleanup = owner.cleanup(15) if owner is not None else None
    (output / "cleanup.json").write_text(json.dumps(cleanup, indent=2) + "\n", encoding="utf-8")
    if primary is not None:
        raise primary
    if cleanup is None or cleanup["errors"] or not cleanup["treeEmpty"]:
        raise RuntimeError("Producer cleanup failed; see cleanup.json")
    manifest = dict(license="MIT; original project-authored document content. LibreOffice is development-only and not redistributed.",
        producer=pin, platform="Windows x86-64", uiLocale="en-US", processLocale="en_US.UTF-8", requestedTimezone="UTC",
        initialSaveVersionOption=default_version, odf13SaveVersionOption=11,
        saveApi="XStorable.storeAsURL", packageRewriting=False, readOnlyReadbackVerified=True,
        recipeSha256=sha(Path(__file__)), cases=cases)
    (output / "corpus.json").write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


if __name__ == "__main__":
    if len(sys.argv) != 4:
        raise SystemExit("create-producer-corpus.py <pinned-soffice.com> <pinned-MSI> <new-output-directory>")
    run(*(Path(value).resolve() for value in sys.argv[1:]))
