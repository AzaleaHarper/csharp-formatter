#!/usr/bin/env python3
"""test-results-annotations.py <folder-with-.trx-files> [<title> [<folder-with-the-test-projects>]]

Reads the result files `dotnet test --logger trx` wrote and prints them as GitHub workflow
annotations, so a run's page says what passed and what failed without opening a log:

- one notice with the counts of every test project, when it began and how long its first test took to come;
- for each project with failed tests, one notice that counts them by test class;
- errors that name every failed test with its message, as many tests to an error as fit.

GitHub cuts an annotation's text at 4,096 characters and keeps ten of a kind from one step. So an
error is filled up to a limit below that, and there are at most nine of them: the projects with
the fewest failed tests come first, and when the room runs out the last error says how many tests
it does not name. The notices by class count them all.

With the folder of the test projects given, an error also names every project in it without a
result: when a test host never starts, the file written for its project does not say whose it is.

Exit 1 when a test failed, a test run ended early, a project did not run or no result file exists;
exit 0 otherwise.
"""
import collections
import datetime
import glob
import os
import re
import sys
import xml.etree.ElementTree as ET

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
MOST_ERRORS = 9      # error annotations in all
MOST_TEXT = 3800     # characters of one annotation's text, as it is written
MOST_NAME = 200      # of a test's name: a row of a theory carries its arguments
MOST_CHARS = 300     # of a test's message
MOST_NOTE = 1200     # of a note of the test run
ROOM_FOR_THE_LAST_LINE = 400
POINTER = re.compile(r"[\u2191\u2193] \(pos \d+\)")   # drawn by xunit above and below a difference

NO_NAME = "(a project its result file does not name)"

Line = collections.namedtuple("Line", "text project is_test")


def escape(text):
    """A message for a workflow command: its line breaks and percent signs written out."""
    return text.replace("%", "%25").replace("\r", "").replace("\n", "%0A")


def cut(text, most):
    return text if len(text) <= most else text[:most - 3] + "..."


def cut_middle(text, most):
    """The beginning and the end: a crashed test host's note ends with the reason."""
    return text if len(text) <= most else text[:most // 3] + " ... " + text[-(most - most // 3 - 5):]


def project_of(run):
    for unit_test in run.iterfind("t:TestDefinitions/t:UnitTest", NS):
        storage = unit_test.get("storage")
        if storage:
            return os.path.splitext(os.path.basename(storage.replace("\\", "/")))[0]
    return NO_NAME


def projects_in(folder):
    """The test projects in the folder, one folder each, by the name their results carry. What lies
    deeper is a test's own material."""
    paths = glob.glob(os.path.join(folder, "*", "*.csproj"))
    return sorted(os.path.splitext(os.path.basename(path))[0] for path in paths)


def name_of(result, project):
    """The test's name without the namespace that is the project's name."""
    name = result.get("testName") or "(no name)"
    prefix = project + "."
    return name[len(prefix):] if name.lower().startswith(prefix.lower()) else name


def class_of(name):
    """What stands before the method in a test's name; the arguments of a theory's row are set aside."""
    method = name.split("(", 1)[0]
    return method.rsplit(".", 1)[0] if "." in method else "(no class)"


def message_of(result):
    """A failed test's message on one line: its lines joined, without the lines that only point."""
    message = result.findtext("t:Output/t:ErrorInfo/t:Message", default="", namespaces=NS)
    parts = [" ".join(line.split()) for line in message.splitlines()]
    parts = [part for part in parts if part and not POINTER.fullmatch(part)]
    return cut(" | ".join(parts), MOST_CHARS) if parts else "(no message)"


def notes_of(run):
    """What the test platform itself said went wrong, such as a test host that crashed or was
    stopped for hanging. The xunit runner also echoes every failed test as such a note, with its
    message and stack trace: those are named from the results already."""
    notes = []
    for info in run.iterfind("t:ResultSummary/t:RunInfos/t:RunInfo", NS):
        text = " ".join(info.findtext("t:Text", default="", namespaces=NS).split())
        if text and info.get("outcome") == "Error" and not text.startswith("[xUnit.net"):
            notes.append(cut_middle(text, MOST_NOTE))
    return notes


def moment(text):
    """A time of a result file: .NET writes seven digits of a second."""
    try:
        return datetime.datetime.fromisoformat(re.sub(r"(\.\d{6})\d+", r"\1", text or ""))
    except ValueError:
        return None


def timing_of(run):
    """When the project's run began, its first test and its end: a test host that is slow to answer shows."""
    times = run.find("t:Times", NS)
    start = moment(times.get("start")) if times is not None else None
    if start is None:
        return ""
    end = moment(times.get("finish"))
    tests = [moment(result.get("startTime")) for result in run.iterfind("t:Results/t:UnitTestResult", NS)]
    tests = [test for test in tests if test is not None]
    text = "; began %s" % start.strftime("%H:%M:%S")
    if tests:
        text += ", first test after %d s" % (min(tests) - start).total_seconds()
    return text + (", took %d s" % (end - start).total_seconds() if end is not None else "")


def running_at_a_crash(folder):
    """The tests that had begun and not ended when a test host died, by project: the test platform
    writes them to a Sequence file, once more in a copy, when it runs with one of its --blame options."""
    running = collections.defaultdict(set)
    for path in glob.glob(os.path.join(folder, "**", "Sequence_*.xml"), recursive=True):
        for test in ET.parse(path).getroot().iterfind("Test"):
            if test.get("Completed") == "False":
                project = os.path.splitext(os.path.basename((test.get("Source") or "").replace("\\", "/")))[0]
                running[project].add(test.get("DisplayName") or test.get("Name") or "(no name)")
    return running


def pack(lines):
    """The lines as texts of at most MOST_TEXT characters, at most MOST_ERRORS of them. A text that
    starts in the middle of a project says which one. Returns the texts and the lines left over."""
    texts = []
    left = collections.deque(lines)
    while left and len(texts) < MOST_ERRORS:
        last = len(texts) == MOST_ERRORS - 1
        room = MOST_TEXT - (ROOM_FOR_THE_LAST_LINE if last else 0)
        text = []
        if left[0].is_test:
            text.append("== %s (continued)" % left[0].project)
        size = sum(len(escape(line)) + 3 for line in text)
        taken = 0
        while left:
            length = len(escape(left[0].text)) + 3     # the line break is written as %0A
            if taken and size + length > room:
                break
            text.append(left.popleft().text)
            size += length
            taken += 1
        texts.append(text)
    return texts, list(left)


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
    running = running_at_a_crash(argv[1])
    counts = []
    by_class = []    # (project, number failed, lines)
    blocks = []      # (number failed, project, lines)
    seen = set()
    for path in files:
        run = ET.parse(path).getroot()
        project = project_of(run)
        seen.add(project.lower())
        summary = run.find("t:ResultSummary", NS)
        counters = summary.find("t:Counters", NS) if summary is not None else None
        number = lambda key: int(counters.get(key, "0")) if counters is not None else 0
        failed = [result for result in run.iterfind("t:Results/t:UnitTestResult", NS) if result.get("outcome") == "Failed"]
        counts.append(
            "%s: %d passed, %d failed, %d not run%s"
            % (project, number("passed"), number("failed"), number("total") - number("executed"), timing_of(run)))
        outcome = summary.get("outcome") if summary is not None else "(no summary)"
        ended_early = outcome not in ("Completed", "Passed")
        notes = notes_of(run) if ended_early else []
        if not failed and not notes and not ended_early:
            continue
        head = "== %s: %d failed" % (project, len(failed))
        if ended_early and not failed:
            head += "; the test run ended as '%s'" % outcome
        lines = [Line(head, project, False)]
        lines += [Line("Note of the test run: " + note, project, False) for note in notes]
        lines += [Line("Running when it ended: " + cut(name, MOST_NAME), project, False)
                  for source in running if source.lower() == project.lower() for name in sorted(running[source])]
        names = sorted(name_of(result, project) for result in failed)
        messages = {}
        for result in failed:
            messages.setdefault(name_of(result, project), message_of(result))
        lines += [Line("%s: %s" % (cut(name, MOST_NAME), messages[name]), project, True) for name in names]
        blocks.append((len(failed), project, lines))
        if failed:
            classes = collections.Counter(class_of(name) for name in names)
            by_class.append((project, len(failed), ["%d  %s" % (count, name) for name, count in sorted(classes.items(), key=lambda item: (-item[1], item[0]))]))

    for project in projects_in(argv[3]) if len(argv) > 3 else []:
        if project.lower() not in seen:
            counts.append("%s: did not run" % project)
            blocks.append((0, project, [Line("== %s: did not run" % project, project, False)]))

    print("::notice title=%s::%s" % (title, escape("\n".join(sorted(counts)))))
    for project, count, lines in sorted(by_class):
        shown = []
        while lines and sum(len(line) + 3 for line in shown) + len(lines[0]) + 3 <= MOST_TEXT - ROOM_FOR_THE_LAST_LINE:
            shown.append(lines.pop(0))
        if lines:
            shown.append("(and %d more classes)" % len(lines))
        print("::notice title=%s - %s - %d failed, by class::%s" % (title, project, count, escape("\n".join(shown))))

    texts, left = pack([line for block in sorted(blocks, key=lambda block: block[:2]) for line in block[2]])
    if left:
        unnamed = collections.Counter(line.project for line in left if line.is_test)
        texts[-1].append(
            "(These notes are full. Not written: %d failed tests (%s) and %d other lines. The notices by class count every failed test.)"
            % (sum(unnamed.values()), ", ".join("%d of %s" % (unnamed[project], project) for project in sorted(unnamed)) or "none",
               sum(1 for line in left if not line.is_test)))
    for index, text in enumerate(texts):
        print("::error title=%s - failed tests (%d of %d)::%s" % (title, index + 1, len(texts), escape("\n".join(text))))
    return 1 if blocks else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
