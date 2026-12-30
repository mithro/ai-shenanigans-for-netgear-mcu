"""Tests of tools/hwtest.py and tools/mkopen.py.

The captures are short made-up texts.  None of them is from hardware.
"""
import os
import subprocess
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "tools"))
import hwtest  # noqa: E402
import mkopen  # noqa: E402

GOOD = """HWTEST 2 all 12345678
BEGIN one
one.fixed = 01
one.info ? 5
END one
BEGIN clock
clock.speed ~ 100
[1.0] clock.mark_0000 ? x
[6.0] clock.mark_01f4 ? x
END clock
HWTEST DONE timeouts 0
"""
UNFINISHED = GOOD[: GOOD.index("END clock")]

# (name, capture, texts that the report must contain, number of problems)
CASES = [
    ("same", GOOD, [], 0),
    ("noise before the start", "\x00garbage\none.fixed = 09\n" + GOOD, [], 0),
    ("information differs", GOOD.replace("? 5", "? 6"), [], 0),
    ("within the tolerance", GOOD.replace("~ 100", "~ 104"), [], 0),
    ("outside the tolerance", GOOD.replace("~ 100", "~ 110"), ["speed: hardware 110, simulation 100"], 1),
    ("not a number", GOOD.replace("~ 100", "~ overflow"), ["speed: hardware overflow"], 1),
    ("value differs", GOOD.replace("= 01", "= 02"), ["fixed: hardware 02, simulation 01"], 1),
    ("information missing", GOOD.replace("one.info ? 5\n", ""), ["info: MISSING"], 1),
    ("extra result", GOOD.replace("END one", "one.more = 1\nEND one"), ["more: only in the capture"], 1),
    ("kind changed", GOOD.replace("fixed =", "fixed ?"), ["fixed: the capture has '?' and the simulation '='"], 1),
    ("mark missing", GOOD.replace("[6.0] clock.mark_01f4 ? x\n", ""), ["mark_01f4: MISSING"], 1),
    ("no time stamps", GOOD.replace("[1.0] ", "").replace("[6.0] ", ""), ["note: the capture has no time stamps"], 0),
    ("clock differs", GOOD.replace("[6.0]", "[5.5]"), ["time between marks: hardware 4.50 s"], 1),
    ("test missing", GOOD[: GOOD.index("BEGIN clock")] + "HWTEST DONE timeouts 0\n", ["clock: MISSING"], 1),
    ("cut off", UNFINISHED, ["stops before the end", "no complete HWTEST DONE"], 2),
    ("timeouts", GOOD.replace("timeouts 0", "timeouts 3"), ["timeouts: hardware 3, simulation 0"], 1),
    ("timeout between tests", GOOD.replace("BEGIN one", "TIMEOUT outside a result\nBEGIN one"), [], 0),
    ("finished twice", GOOD + GOOD, [], 0),
    ("restarted", UNFINISHED + GOOD, ["started 2 times and finished 1 times"], 1),
    ("restarted after a good run", GOOD + UNFINISHED, ["started 2 times and finished 1 times"], 1),
]
REFUSED = [
    ("other build", GOOD.replace("12345678", "87654321"), "build 87654321"),
    ("other program", GOOD.replace(" all ", " clock "), "program clock"),
    ("other format", GOOD.replace("HWTEST 2", "HWTEST 3"), "format 3"),
    ("old format", GOOD.replace("HWTEST 2 all 12345678", "HWTEST 1"), "format 1"),
]


def compare_captures():
    simulated = hwtest.parse(GOOD)[-1]
    bad = []
    for name, capture, texts, count in CASES:
        chosen, problems = hwtest.choose_run(hwtest.parse(capture), simulated["id"])
        report, differences = hwtest.compare(simulated, chosen, 5)
        report = "\n".join(problems + report)
        if differences + len(problems) != count or any(x not in report for x in texts):
            bad.append(f"{name}: {differences + len(problems)} problems, expected {count}:\n{report}")
    for name, capture, text in REFUSED:
        try:
            hwtest.choose_run(hwtest.parse(capture), simulated["id"])
            bad.append(f"{name}: was not refused")
        except hwtest.Failure as e:
            if text not in str(e):
                bad.append(f"{name}: wrong message {e}")
    if bad:
        raise AssertionError("\n".join(bad))


def check_image_builder(program, directory):
    """program is an Intel HEX file.  Checks the overlay and the error messages."""
    def run(*arguments):
        return subprocess.run([sys.executable, mkopen.__file__, *arguments], capture_output=True, text=True)

    path = {x: os.path.join(directory, x) for x in ("dump", "short", "empty.ihx", "out", "missing")}
    dump = b"\x00\x40" + bytes(i * 7 & 0xFF for i in range(0x100000 - 2))
    with open(path["dump"], "wb") as f:
        f.write(dump)
    with open(path["short"], "wb") as f:
        f.write(dump[:-1])
    with open(path["empty.ihx"], "w") as f:
        f.write(":00000001FF\n")

    result = run("--overlay", path["dump"], program, path["out"])
    assert result.returncode == 0, result.stderr
    with open(path["out"], "rb") as f:
        image = f.read()
    os.remove(path["out"])      # an overlay does not replace a file
    changed = [i for i in range(0x100000) if image[i] != dump[i]]
    markers = {a + i for a in (0x4000, 0x10000, 0x1C000, 0x28000) for i in range(6)}
    assert len(image) == len(dump) and all(i < 0x4000 or i in markers for i in changed), "the overlay changed too much"
    assert image[0x10000:0x10006] == b"BANK02" and mkopen.BUILD_ID not in image, "the overlay is not complete"

    for arguments, text in (
            ((path["missing"], path["out"]), "No such file"),
            ((path["empty.ihx"], path["out"]), "contains no code"),
            ((path["dump"], path["out"]), "codec can't decode"),
            (("--size", "0x8000", program, path["out"]), "too small"),
            (("--overlay", path["short"], program, path["out"]), "not a complete"),
            (("--overlay", path["missing"], program, path["out"]), "No such file"),
            (("--overlay", path["dump"], "--mac", "020000000001", program, path["out"]), "cannot be used"),
            (("--mac", "0200", "--size", "0x200000", program, path["out"]), "invalid mac_address"),
    ):
        result = run(*arguments)
        assert result.returncode != 0 and text in result.stderr and "Traceback" not in result.stderr, \
            f"{arguments}: expected '{text}', got {result.stderr}"

    # Neither the dump nor any other file may be overwritten, also not through a link
    link = os.path.join(directory, "link")
    os.symlink(path["dump"], link)
    with open(program, "rb") as f:
        code = f.read()
    for arguments, text in (
            (("--overlay", path["dump"], program, path["dump"]), "is the same file"),
            (("--overlay", path["dump"], program, link), "is the same file"),
            (("--overlay", path["dump"], program, path["short"]), "must be a new file"),
            ((program, program), "is the same file"),
    ):
        result = run(*arguments)
        assert result.returncode != 0 and text in result.stderr, f"{arguments}: expected '{text}', got {result.stderr}"
    for name, content in ((path["dump"], dump), (path["short"], dump[:-1]), (program, code)):
        with open(name, "rb") as f:
            assert f.read() == content, f"{name} was overwritten"
