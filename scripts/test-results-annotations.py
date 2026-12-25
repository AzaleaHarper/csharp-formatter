#!/usr/bin/env python3
"""test-results-annotations.py <folder-with-.trx-files> [<title>]

Reads the result files `dotnet test --logger trx` wrote and prints them as GitHub workflow
annotations, so a run's page says what passed and what failed without opening a log: one notice
with the counts of every test project, and one error for each project with failed tests, naming
the tests and the first line of each message. Exit 1 when a test failed, a test host did not finish
or no result file exists; exit 0 otherwise.
"""
import glob
import os
import sys
import xml.etree.ElementTree as ET

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
MOST_TESTS = 25      # failed tests named in one annotation
MOST_CHARS = 220     # of a test's message


def escape(text):
    """A message for a workflow command: its line breaks and percent signs written out."""
    return text.replace("%", "%25").replace("\r", "").replace("\n", "%0A")


def project_of(run, path):
    for unit_test in run.iterfind("t:TestDefinitions/t:UnitTest", NS):
        storage = unit_test.get("storage")
        if storage:
            return os.path.splitext(os.path.basename(storage.replace("\\", "/")))[0]
    return os.path.splitext(os.path.basename(path))[0]


def main(argv):
    if len(argv) < 2:
        print(__doc__.strip(), file=sys.stderr)
        return 2
    # A test's name may hold any character; Python on Windows would otherwise write in the ANSI code page.
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    title = argv[2] if len(argv) > 2 else "Tests"
    files = sorted(glob.glob(os.path.join(argv[1], "**", "*.trx"), recursive=True))
    if not files:
        print("::error title=%s::No test result file was written: the test run did not start." % title)
        return 1
    counts = []
    bad = False
    for path in files:
        run = ET.parse(path).getroot()
        name = project_of(run, path)
        summary = run.find("t:ResultSummary", NS)
        counters = summary.find("t:Counters", NS) if summary is not None else None
        number = lambda key: int(counters.get(key, "0")) if counters is not None else 0
        failed = [result for result in run.iterfind("t:Results/t:UnitTestResult", NS) if result.get("outcome") == "Failed"]
        counts.append(
            "%s: %d passed, %d failed, %d not run" % (name, number("passed"), number("failed"), number("total") - number("executed")))
        lines = []
        for result in failed[:MOST_TESTS]:
            message = result.findtext("t:Output/t:ErrorInfo/t:Message", default="", namespaces=NS).strip()
            first = message.splitlines()[0] if message else "(no message)"
            lines.append("%s: %s" % (result.get("testName"), first[:MOST_CHARS]))
        if len(failed) > MOST_TESTS:
            lines.append("(and %d more)" % (len(failed) - MOST_TESTS))
        finished = summary is not None and summary.get("outcome") in ("Completed", "Passed")
        if not finished:
            # A test host that crashed or was stopped for hanging: the run's own notes say which test.
            # Beside failed tests only the notes marked as errors count; the others are routine.
            infos = run.iterfind("t:ResultSummary/t:RunInfos/t:RunInfo", NS)
            notes = [info.findtext("t:Text", default="", namespaces=NS).strip() for info in infos if not failed or info.get("outcome") == "Error"]
            notes = [note for note in notes if note]
            if notes or not failed:
                lines.append("The test host did not finish. " + " ".join(notes)[:900])
        if lines:
            bad = True
            print("::error title=%s - %s - %d failed::%s" % (title, name, len(failed), escape("\n".join(lines))))
    print("::notice title=%s::%s" % (title, escape("\n".join(sorted(counts)))))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
