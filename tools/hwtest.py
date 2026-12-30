#!/usr/bin/env python3
"""Run a hardware test program in Renode and compare its output with a real switch.

    hwtest.py IMAGE                     run and print the output
    hwtest.py IMAGE --save FILE         run and save the output
    hwtest.py IMAGE --compare CAPTURE   run and compare with a serial capture

The programs are built by firmware-open/Makefile; firmware-open/README.md describes them.
A capture is the text that the same image printed on hardware.  Lines may start with a
time in seconds, as from "ts -s '%.s'"; then the clock is compared as well.

Exit status: 0 = no differences, 1 = differences, 2 = something went wrong.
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
FLASH_SIZE = 0x200000
DONE = "HWTEST DONE"
STAMP = re.compile(r"\[?(\d+\.\d+)\]?\s+(.*)")
RESULT = re.compile(r"(\w+)\.(\w+) ([=~?]) (.*)")


class Failure(Exception):
    pass


def run(image, renode, timeout):
    """Return the program's output, each line with the simulated time in seconds."""
    if shutil.which(renode) is None:
        raise Failure(f"{renode} was not found; set --renode or RENODE")
    with open(image, "rb") as f:
        flash = f.read().ljust(FLASH_SIZE, b"\xff")
    if len(flash) > FLASH_SIZE or flash[:2] != b"\x00\x40":
        raise Failure(f"{image} is not a flash image")
    with tempfile.TemporaryDirectory() as work:
        output = os.path.join(work, "output.txt")
        with open(os.path.join(work, "flash.bin"), "wb") as f:
            f.write(flash)
        hook = (f"f = open('{output}', 'a'); f.write('[%.6f] %s\\n' % "
                "(uart.GetMachine().ElapsedVirtualTime.TimeElapsed.TotalSeconds, line)); f.close()")
        with open(os.path.join(work, "run.resc"), "w") as f:
            f.write(f"$flash=@{work}/flash.bin\ninclude @{ROOT}/renode/gs105pe.resc\n"
                    f'uart AddLineHook "" "{hook}"\nstart\n')
        with open(os.path.join(work, "log.txt"), "w+") as log:
            process = subprocess.Popen(
                [renode, "--console", "--disable-xwt", "--plain", os.path.join(work, "run.resc")],
                stdin=subprocess.PIPE, stdout=log, stderr=subprocess.STDOUT)
            text = ""
            try:
                deadline = time.monotonic() + timeout
                while DONE not in text and time.monotonic() < deadline and process.poll() is None:
                    time.sleep(0.2)
                    if os.path.exists(output):
                        with open(output) as f:
                            text = f.read()
            finally:
                process.kill()
                process.wait()
            if DONE not in text:
                log.seek(0)
                raise Failure(f"the program did not finish in Renode.\n{text}\nRenode's log:\n{log.read()[-3000:]}")
    # The program ends its lines with CR and LF, which Renode takes for two lines
    return "".join(x for x in text.splitlines(True) if x.split("]", 1)[-1].strip())


def parse(text):
    """Return {test: {"results": {key: (kind, value)}, "times": {key: seconds}, "done": bool}}.

    Everything that is not a result is ignored, such as noise from before the start.
    If the switch was restarted during the capture, the last run of each test counts.
    """
    tests, current = {}, None
    for line in text.splitlines():
        line, stamp = line.strip(), None
        match = STAMP.fullmatch(line)
        if match:
            stamp, line = float(match[1]), match[2]
        if line.startswith("BEGIN "):
            current = tests[line[6:]] = {"results": {}, "times": {}, "done": False}
        elif line.startswith("END ") and tests.get(line[4:]) is not None:
            tests[line[4:]]["done"] = True
        elif (match := RESULT.fullmatch(line)) and current is not None and tests.get(match[1]) is current:
            current["results"][match[2]] = (match[3], match[4])
            if stamp is not None:
                current["times"][match[2]] = stamp
    return tests


def mark_time(test):
    """Seconds between the first and last mark line, or None without time stamps."""
    times = [t for key, t in test["times"].items() if key.startswith("mark_")]
    return times[-1] - times[0] if len(times) > 1 else None


def is_close(a, b, tolerance):
    return abs(a - b) <= tolerance / 100 * max(abs(a), abs(b))


def compare(simulated, captured, tolerance):
    """Return a list of lines for the report and the number of tests that differ."""
    report, bad = [], 0
    for name, sim in simulated.items():
        hardware = captured.get(name)
        if hardware is None:
            report.append(f"{name}: MISSING from the capture")
            bad += 1
            continue
        lines = [] if hardware["done"] else ["the capture stops before the end of this test"]
        for key in dict.fromkeys([*sim["results"], *hardware["results"]]):
            kind, expected = sim["results"].get(key, ("=", "nothing"))
            _, got = hardware["results"].get(key, ("=", "nothing"))
            same = kind == "?" or expected == got
            if not same and kind == "~":
                try:
                    same = is_close(float(expected), float(got), tolerance)
                except ValueError:
                    pass
            if not same:
                lines.append(f"{key}: hardware {got}, simulation {expected}")
        times = mark_time(sim), mark_time(hardware)
        if None not in times and not is_close(*times, 1):
            lines.append(f"time between marks: hardware {times[1]:.2f} s, simulation {times[0]:.2f} s")
        report.append(f"{name}: {'DIFFERENT' if lines else 'same'}")
        report += [f"    {x}" for x in lines]
        if name == "clock" and None in times:
            report.append("    note: no time stamps, so the clock was not compared with a wall clock")
        bad += bool(lines)
    for name in captured.keys() - simulated.keys():
        report.append(f"{name}: only in the capture, not in this image")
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
                raise Failure(f"{a.compare} contains no test output")
        text = run(a.image, a.renode, a.timeout)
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
    report, bad = compare(parse(text), captured, a.tolerance)
    print("\n".join(report))
    print(f"{bad} test(s) differ" if bad else "No differences")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
