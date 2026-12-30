#!/usr/bin/env python3
"""Run a hardware test program in Renode and compare its output with a real switch.

    hwtest.py IMAGE                     run and print the output
    hwtest.py IMAGE --save FILE         run and save the output
    hwtest.py IMAGE --compare CAPTURE   run and compare with a serial capture

The programs are built by firmware-open/Makefile; firmware-open/README.md describes them.
A capture is the text that the same image printed on hardware; the program name and build id
in its first line are checked.  Lines may start with a time in seconds, as from "ts -s '%.s'"; then the clock is compared as well.

Exit status: 0 = no differences, 1 = differences, 2 = the comparison was not possible.
"""
import argparse
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FLASH_SIZES = (0x100000, 0x200000)
VERSION = "2"
HEADER = re.compile(r"HWTEST (\d+)(?: (\S+) (\S+))?")
DONE = re.compile(r"HWTEST DONE timeouts (\d+)")
STAMP = re.compile(r"\[?(\d+\.\d+)\]?\s+(.*)")
RESULT = re.compile(r"(\w+)\.(\w+) ([=~?]) (.*)")


class Failure(Exception):
    pass


def run(image, renode, timeout):
    """Return the program's output, each line with the simulated time in seconds."""
    if shutil.which(renode) is None:
        raise Failure(f"{renode} was not found; set --renode or RENODE")
    with open(image, "rb") as f:
        flash = f.read()
    if len(flash) > FLASH_SIZES[-1] or flash[:2] != b"\x00\x40":
        raise Failure(f"{image} is not a flash image")
    # A whole 1 MB flash is simulated as such.  Short images get the default of 2 MB.
    size = len(flash) if len(flash) in FLASH_SIZES else FLASH_SIZES[-1]
    flash = flash.ljust(size, b"\xff")
    with open(os.path.join(ROOT, "renode", "gs105pe.repl")) as f:
        platform = f.read().replace(f"size: {FLASH_SIZES[-1]:#x}", f"size: {size:#x}")
    with tempfile.TemporaryDirectory() as work:
        output = os.path.join(work, "output.txt")
        with open(os.path.join(work, "flash.bin"), "wb") as f:
            f.write(flash)
        with open(os.path.join(work, "gs105pe.repl"), "w") as f:
            f.write(platform)
        hook = (f"f = open('{output}', 'a'); f.write('[%.6f] %s\\n' % "
                "(uart.GetMachine().ElapsedVirtualTime.TimeElapsed.TotalSeconds, line)); f.close()")
        with open(os.path.join(work, "run.resc"), "w") as f:
            f.write(f"$flash=@{work}/flash.bin\n$platform=@{work}/gs105pe.repl\ninclude @{ROOT}/renode/gs105pe.resc\n"
                    f'uart AddLineHook "" "{hook}"\nstart\n')
        with open(os.path.join(work, "log.txt"), "w+") as log:
            process = subprocess.Popen(
                [renode, "--console", "--disable-xwt", "--plain", os.path.join(work, "run.resc")],
                stdin=subprocess.PIPE, stdout=log, stderr=subprocess.STDOUT)
            text = ""
            try:
                deadline = time.monotonic() + timeout
                while not DONE.search(text) and time.monotonic() < deadline and process.poll() is None:
                    time.sleep(0.2)
                    if os.path.exists(output):
                        with open(output) as f:
                            text = f.read()
            finally:
                process.kill()
                process.wait()
            if not DONE.search(text):
                log.seek(0)
                raise Failure(f"the program did not finish in Renode.\n{text}\nRenode's log:\n{log.read()[-3000:]}")
    # The program ends its lines with CR and LF, which Renode takes for two lines
    return "".join(x for x in text.splitlines(True) if x.split("]", 1)[-1].strip())


def parse(text):
    """Return a list with one entry for each time the program was started.

    Everything that is not a result is ignored, such as noise from before the start.
    """
    runs, current = [], None
    for line in text.splitlines():
        line, stamp = line.strip(), None
        match = STAMP.fullmatch(line)
        if match:
            stamp, line = float(match[1]), match[2]
        if match := HEADER.fullmatch(line):
            runs.append({"id": match.groups(), "tests": {}, "timeouts": None})
            current = None
        elif not runs:
            continue
        elif match := DONE.fullmatch(line):
            runs[-1]["timeouts"] = int(match[1])
        elif line.startswith("BEGIN "):
            current = runs[-1]["tests"][line[6:]] = {"results": {}, "times": {}, "done": False}
        elif line.startswith("END ") and line[4:] in runs[-1]["tests"]:
            runs[-1]["tests"][line[4:]]["done"] = True
            current = None
        elif (match := RESULT.fullmatch(line)) and current is not None and runs[-1]["tests"].get(match[1]) is current:
            current["results"][match[2]] = (match[3], match[4])
            if stamp is not None:
                current["times"][match[2]] = stamp
    return runs


def choose_run(runs, expected):
    """Return the last complete run of a capture, or else the last one, and problems with the others."""
    for run_ in runs:
        version, program, build = run_["id"]
        if version != VERSION:
            raise Failure(f"the capture has format {version}, this tool needs format {VERSION}")
        if (program, build) != expected[1:]:
            raise Failure(f"the capture is from program {program} build {build}, "
                          f"the image is program {expected[1]} build {expected[2]}")
    complete = [x for x in runs if x["timeouts"] is not None]
    problems = []
    if len(complete) < len(runs) and len(runs) > 1:
        problems.append(f"the program started {len(runs)} times and finished {len(complete)} times; "
                        "remove the unfinished runs from the capture if you restarted the switch yourself")
    return (complete or runs)[-1], problems


def is_close(a, b, tolerance):
    return abs(a - b) <= tolerance / 100 * max(abs(a), abs(b))


def compare_marks(sim, hardware):
    """Compare the time between the first and last mark line.  Returns (problem, note)."""
    marks = [key for key in sim["results"] if key.startswith("mark_")]
    if not marks or any(key not in hardware["results"] for key in marks):
        return None, None       # missing lines are reported with the other results
    if any(key not in hardware["times"] for key in marks):
        return None, "the capture has no time stamps, so the clock was not compared with a wall clock"
    expected, got = (x["times"][marks[-1]] - x["times"][marks[0]] for x in (sim, hardware))
    if is_close(expected, got, 1):
        return None, None
    return f"time between marks: hardware {got:.2f} s, simulation {expected:.2f} s", None


def compare_result(key, sim, hardware, tolerance):
    """Return a description of the difference, or None."""
    if hardware is None:
        return f"{key}: MISSING from the capture"
    if sim is None:
        return f"{key}: only in the capture"
    (kind, expected), (other_kind, got) = sim, hardware
    if kind != other_kind:
        return f"{key}: the capture has '{other_kind}' and the simulation '{kind}'"
    if kind == "?" or expected == got:
        return None
    if kind == "~":
        try:
            if is_close(float(expected), float(got), tolerance):
                return None
        except ValueError:
            pass
    return f"{key}: hardware {got}, simulation {expected}"


def compare(simulated, captured, tolerance):
    """Return a list of lines for the report and the number of problems."""
    report, bad = [], 0
    for name, sim in simulated["tests"].items():
        hardware = captured["tests"].get(name)
        if hardware is None:
            report.append(f"{name}: MISSING from the capture")
            bad += 1
            continue
        lines = [] if hardware["done"] else ["the capture stops before the end of this test"]
        for key in dict.fromkeys([*sim["results"], *hardware["results"]]):
            lines.append(compare_result(key, sim["results"].get(key), hardware["results"].get(key), tolerance))
        problem, note = compare_marks(sim, hardware)
        lines = [x for x in [*lines, problem] if x]
        report.append(f"{name}: {'DIFFERENT' if lines else 'same'}")
        report += [f"    {x}" for x in lines]
        if note:
            report.append(f"    note: {note}")
        bad += bool(lines)
    for name in captured["tests"]:
        if name not in simulated["tests"]:
            report.append(f"{name}: only in the capture")
            bad += 1
    if captured["timeouts"] is None:
        report.append("the capture has no complete HWTEST DONE line: the program stopped or the capture was cut")
        bad += 1
    elif captured["timeouts"] != simulated["timeouts"]:
        report.append(f"timeouts: hardware {captured['timeouts']}, simulation {simulated['timeouts']}")
        bad += 1
    return report, bad


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("image")
    p.add_argument("--save", metavar="FILE", help="write the simulation's output to a file")
    p.add_argument("--compare", metavar="CAPTURE", help="text captured from a real switch")
    p.add_argument("--tolerance", type=float, default=5, help="percent, for measured values (default 5)")
    p.add_argument("--renode", default=os.environ.get("RENODE", "renode"))
    p.add_argument("--timeout", type=float, default=300, help="seconds (default 300)")
    a = p.parse_args()
    try:
        captured = None
        if a.compare:
            with open(a.compare, encoding="ascii", errors="replace") as f:
                captured = parse(f.read())
            if not captured:
                raise Failure(f"{a.compare} contains no line \"HWTEST {VERSION} PROGRAM BUILD\"")
        text = run(a.image, a.renode, a.timeout)
        if captured:
            simulated = parse(text)[-1]
            captured, problems = choose_run(captured, simulated["id"])
        if a.save:
            with open(a.save, "w") as f:
                f.write(text)
    except (Failure, OSError) as e:
        print(f"hwtest: {e}", file=sys.stderr)
        return 2
    if captured is None:
        if not a.save:
            print(text, end="")
        return 0
    report, bad = compare(simulated, captured, a.tolerance)
    bad += len(problems)
    print("\n".join(problems + report))
    print(f"{bad} difference(s)" if bad else "No differences")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
