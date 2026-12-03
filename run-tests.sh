#!/usr/bin/env bash
# Hydra test runner — five lanes: native (this Mac), linux (headless X11 container), desktops (headless
# desktop container), hyprland (a real Hyprland in a qemu VM), windows (real box).
#
#   - mac     → runs natively on this Mac. Windows-only tests self-skip; the [Category("Linux")] X11
#               tests self-skip too (no DISPLAY, and libX11 never loads), so a plain `dotnet test`
#               is safe. This is what runs on every commit.
#   - linux   → the WHOLE suite on Linux: the image built from Tests/Linux (the newest Ubuntu with .NET 10,
#               Xvfb, Node LTS, stable Rust, Python), as a user that is not root, with uinput test devices
#               and a scoped IPv6 link-local address. CI's test-linux job runs this same lane.
#   - desktops → the [Category("Desktops")] tests against real headless GNOME (mutter), KDE (kwin,
#               Wayland and X11) and openbox desktops, in the Fedora image built from Tests/Wayland.
#   - hyprland → the same tests against a real Hyprland on a qemu VM's virtio-gpu (Tests/Wayland/vm/vm.sh).
#               No qemu on this host is a clean skip.
#   - windows → the Windows-only tests (WinKeyResolver ToUnicodeEx, ProcessLock file locking) and the
#               rest of the suite, on the real Windows box. The working tree is synced over SSH to
#               $WIN_DIR and built/tested there. The box keeps its own bin/obj between runs and nothing
#               else of the old tree, and every synced file lands with a fresh mtime, so each run
#               compiles exactly what it was sent.
#
#               Needs an SSH host whose login shell is pwsh 7 (an erebus agent's own SSH server) and the
#               .NET SDK, named
#               by HYDRA_WINDOWS_TEST_HOST — TEST_ in the name because this box is only ever somewhere to
#               RUN THE SUITE, and nothing about running Hydra itself reads it. There is deliberately no
#               default: a hostname baked in here would be one maintainer's machine, and everyone else
#               would get an ssh error for a lane they never asked to have.
#
#               UNSET is a clean skip, because you never claimed to have the box — `./run-tests.sh all`
#               still succeeds, saying plainly which tests it did not cover. SET BUT UNREACHABLE is a
#               FAILURE, because you did claim it. Same contract as the Docker and kernel-mount gates in
#               the sibling repo: a lane that declares it can provide something must fail when it
#               cannot, and a lane that never claimed it may skip.
#
# Usage:
#   ./run-tests.sh          # default: mac, then linux
#   ./run-tests.sh mac      # only the Mac-native run
#   ./run-tests.sh linux    # only the container lane (the whole suite on Linux, under Xvfb)
#   ./run-tests.sh desktops # only the container desktops lane (Category=Desktops)
#   ./run-tests.sh hyprland # only the VM Hyprland lane (Category=Desktops; Tests/Wayland/vm/vm.sh down stops the VM)
#   ./run-tests.sh windows  # only the Windows lane (sync + test on the real box)
#                           # HYDRA_WINDOWS_TEST_FILTER='FullyQualifiedName~X' narrows it to matching tests
#   ./run-tests.sh all      # mac + linux + desktops + hyprland + windows
#   ./run-tests.sh selftest # the runner's OWN oracles — no lanes, ~1s
set -euo pipefail

cd "$(dirname "$0")"

SDK_IMAGE="mcr.microsoft.com/dotnet/sdk:10.0"
SLN="Hydra.sln"
# A lane that had nothing to run says so with its own code, so run_lane never calls a skip a pass.
# 97 because it must not collide with anything a real tool returns: VSTest uses 0/1, docker 125-127,
# ssh 255, a signal 128+n, and Microsoft.Testing.Platform defines meaningful codes in the 2-8 band —
# a lane exiting 3 under that runner would be printed as "skipped" and exit the gate zero.
LANE_SKIPPED=97
WIN_HOST="${HYDRA_WINDOWS_TEST_HOST:-}"
WIN_DIR="${HYDRA_WINDOWS_TEST_PATH:-C:\\tmp\\hydra}"
# a trailing separator would put the $WIN_DIR.sync.tgz staging file inside the tree it replaces
normalise_win_dir() {
	local dir="$1"
	while [ "$dir" != "${dir%\\}" ] && [ "${#dir}" -gt 3 ]; do dir="${dir%\\}"; done
	printf '%s' "$dir"
}
WIN_DIR="$(normalise_win_dir "$WIN_DIR")"

# The sync deletes $WIN_DIR outright, so it must be a dedicated directory at least two levels below a
# drive: C:\ would otherwise wipe C:, and C:\tmp everything else in tmp. Only a drive-letter path with
# backslashes is taken; anything else Windows might map onto a drive (\\host\share, \\?\, a relative or
# drive-relative path, forward slashes) is refused rather than resolved. Each component is plain letters,
# digits, '-', '_', '.' and space, so no quote (pwsh reads four kinds) can break out of the remote commands
# that name the path, and no '.' or '..' component can climb out of it.
win_dir_refusal() {
	local dir="$1"
	case "$dir" in
		*/*) echo "must use backslashes, not /"; return ;;
		\\*) echo "must not start with \\"; return ;;
		[a-zA-Z]:\\*) ;;
		*) echo "must be an absolute path on a drive (C:\\...)"; return ;;
	esac
	local below="${dir:3}" part rest
	[ -n "$below" ] || { echo "is a drive root"; return; }
	rest="$below"
	while [ -n "$rest" ]; do
		part="${rest%%\\*}"
		if [ "$part" = "$rest" ]; then rest=""; else rest="${rest#*\\}"; fi
		case "$part" in
			"") echo "must not contain an empty component"; return ;;
			.|..) echo "must not contain . or .. components"; return ;;
			# Windows drops a trailing dot or space, so C:\tmp\... or 'C:\tmp\ ' would be C:\tmp itself
			*.|*\ ) echo "must not end a directory name with . or space"; return ;;
			*[!a-zA-Z0-9._\ -]*) echo "must name each directory with letters, digits, '-', '_', '.' and space only"; return ;;
		esac
	done
	case "$below" in
		*\\*) ;;
		*) echo "must be at least two directories below a drive"; return ;;
	esac
	# a device name opens the device, whatever directory it is in
	local upper
	upper="$(printf '%s' "$below" | tr '[:lower:]' '[:upper:]')"
	case "\\$upper\\" in
		*\\CON\\*|*\\PRN\\*|*\\AUX\\*|*\\NUL\\*|*\\COM[0-9]\\*|*\\LPT[0-9]\\*|*\\CON.*|*\\PRN.*|*\\AUX.*|*\\NUL.*|*\\COM[0-9].*|*\\LPT[0-9].*)
			echo "must not name a Windows device (CON, NUL, COM1, ...)" ;;
	esac
}
# Kept OUTSIDE the synced tree so a re-sync never wipes the package cache or the fabricated profile.
WIN_NUGET="${HYDRA_WINDOWS_TEST_NUGET_PACKAGES:-C:\\tmp\\nuget-packages}"
WIN_PROFILE="${HYDRA_WINDOWS_TEST_PROFILE:-C:\\tmp\\lane-profile}"
# narrows the Windows lane to a dotnet test filter, to chase one test on the box without the whole suite
WIN_FILTER="${HYDRA_WINDOWS_TEST_FILTER:-}"

# A lane's verdict is STATED, never left to be inferred from the output.
#
# `dotnet test` prints a "Passed!" summary even for a run whose host died half way through — it counts
# what got as far as reporting. The gate that taught us this printed
# "Passed! - Failed: 0, Passed: 1147, Total: 1158" for a suite of 1224, with "Test Run Aborted." on the
# line after it, and the only thing that disagreed was an exit code nobody was reading. Sixty-six tests
# silently did not run and the log's last summary line said everything was fine.
#
# So every lane ends with a line naming itself and its verdict, and an abort is called out for what it
# is: not a failure of the tests that ran, but a run that cannot speak for the ones that did not.
run_lane() {
	local name="$1"; shift
	local log rc
	log="$(mktemp)"
	# shellcheck disable=SC2064 # $log must expand NOW, not when the trap fires.
	trap "rm -f '$log'" RETURN
	# The lane's OWN exit code, not the pipeline's: tee succeeds whatever the tests did. Guarded by
	# `set +e` because -e would abort the script before this line could read it.
	set +e
	"$@" 2>&1 | tee "$log"
	rc=${PIPESTATUS[0]}
	set -e

	# grep exits 0 matched, 1 no match, 2 COULD NOT READ — and `if grep -q` treats 2 exactly like 1,
	# so a log that went missing or was truncated would silently answer "nothing wrong here".
	# `|| var=$?` rather than a bare call: a grep that finds nothing exits 1, and under errexit that
	# would kill this function before it could say anything. Captured this way the status is readable
	# whatever errexit is doing, which matters because 1 (no match) and 2 (could not read) mean
	# opposite things and only one of them is good news.
	local aborted=0 nothing=0
	grep -iqE "Test Run Aborted|Test Run Canceled|Test host process crashed|The active test run was aborted" "$log" || aborted=$?
	grep -iqF "No test matches the given testcase filter" "$log" || nothing=$?
	rm -f "$log"

	if [ "$aborted" -eq 0 ]; then
		echo "── $name: FAILED — the test host died mid-run; the summary above counts only what reported ──" >&2
		return 1
	fi
	if [ "$aborted" -gt 1 ] || [ "$nothing" -gt 1 ]; then
		echo "── $name: FAILED — could not read the lane's own output, so its verdict cannot be trusted ──" >&2
		return 1
	fi
	# A filter that selects nothing EXITS ZERO. The linux lane is the tests hanging off one
	# [Category("Linux")] attribute, so renaming that attribute would otherwise report a green lane
	# for ever while testing nothing at all.
	if [ "$nothing" -eq 0 ]; then
		echo "── $name: FAILED — the filter matched no tests, so this lane covered nothing ──" >&2
		return 1
	fi

	if [ "$rc" -eq "$LANE_SKIPPED" ]; then
		echo "── $name: skipped ──"
		return 0
	fi
	if [ "$rc" -ne 0 ]; then
		echo "── $name: FAILED ──" >&2
		return 1
	fi
	echo "── $name: passed ──"
}

run_mac() {
	echo "── Mac-native tests (Windows/X11 tests self-skip) ─────────────────"
	dotnet test "$SLN"
}

# Container linux lane: the whole suite, built from Tests/Linux. --pull takes the newest of each base image's tag, so
# the lane tests on current software; the build cache keeps an unchanged image to seconds. Tests/Linux/lane.sh runs
# the suite as a user that is not root, under Xvfb started with -noreset (without it the server resets each time its
# last client leaves, and a test connecting during that reset gets no display). Privileged, so it can bind the
# kernel's devtmpfs over /dev/input for the evdev tests' uinput devices and make a link-local interface. NuGet
# packages, crates and the Rust reference build stay in the hydra-linux-cache volume between runs.
run_linux() {
	echo "── Container tests (the whole suite on Linux, headless Xvfb) ──────"
	docker build --pull -t hydra-linux -f Tests/Linux/Dockerfile Tests/Linux || return 1
	docker run --rm --privileged -v "$PWD":/src -v hydra-linux-cache:/cache hydra-linux "$@"
}

# Container desktops lane: the Category=Desktops tests against real headless desktops (mutter, kwin
# Wayland and X11, openbox), each started by the test itself through Tests/Wayland/desktop.sh.
# Two images, because Plasma 6.8 dropped X11: Tests/Wayland/Dockerfile (Fedora 45, kwin Wayland) and
# Tests/Wayland/Dockerfile.kde-x11 (Fedora 44's base repo, kwin_x11 6.6). Each image's HYDRA_DESKTOP_KINDS
# names the desktops its tests start; each run gets its own verdict line.
# Privileged, with the kernel's devtmpfs bound over /dev/input like the linux lane, because one desktop
# combination drives a headless evdev master through uinput.
run_desktops_image() {
	local image="$1" dockerfile="$2"
	echo "── Container desktop tests (Category=Desktops, $image) ─"
	# checked, because run_lane clears errexit: a failed build would otherwise test a stale image
	docker build -t "$image" -f "Tests/Wayland/$dockerfile" Tests/Wayland || return 1
	docker run --rm --privileged -v "$PWD":/src -w /src "$image" bash -c '
		set -e
		mkdir -p /run/devtmpfs /dev/input && mount -t devtmpfs devtmpfs /run/devtmpfs && mount --bind /run/devtmpfs/input /dev/input
		lane.sh dotnet test Hydra.sln --filter "Category=Desktops"
	'
}

# Both images run whatever the first one did, so one failure never hides the other's verdict.
run_desktops() {
	local rc=0
	run_lane desktops run_desktops_image hydra-desktops Dockerfile || rc=1
	run_lane desktops-kde-x11 run_desktops_image hydra-desktops-kde-x11 Dockerfile.kde-x11 || rc=1
	return "$rc"
}

# Hyprland lane: the Category=Desktops tests against a real Hyprland, which needs a KMS device and an active
# seat that no container on a desktop host has. So it runs in a qemu VM (Tests/Wayland/vm/vm.sh: Fedora 45
# with a virtio-gpu), in an Arch image built there from Tests/Wayland/Dockerfile.hyprland, on a fresh copy of
# the tree. Its users' hands are uinput devices, which Hyprland reads through libinput like a real keyboard.
# No qemu is a clean skip, because this host never claimed it could boot the VM; qemu present but the VM
# failing is a failure. The VM stays up after the lane, so the next run skips its boot; `vm.sh down` stops it.
run_hyprland() {
	local why
	if ! why="$(Tests/Wayland/vm/vm.sh check)"; then
		echo "── Hyprland tests: skipped (this host cannot boot the VM) ────────"
		echo "   The Category=Desktops tests against a real Hyprland need a qemu VM with a KMS device; this run" >&2
		echo "   does not cover them. Missing: $(echo "$why" | paste -sd, - | sed 's/,/, /g')." >&2
		return "$LANE_SKIPPED"
	fi
	echo "── VM desktop tests (Category=Desktops, real Hyprland) ───────────"
	Tests/Wayland/vm/vm.sh run lane.sh dotnet test Hydra.sln --filter "Category=Desktops"
}

# ssh exits 255 for its own failures and passes the remote command's status through otherwise, so a 255
# is the link to the box dropping, not anything the lane did there.
win_ssh() {
	local rc=0
	ssh "$WIN_HOST" "$@" || rc=$?
	if [ "$rc" -eq 255 ]; then
		echo "   The ssh link to $WIN_HOST dropped (ssh exit 255), so this lane has no verdict on the tests." >&2
		echo "   Likely cause: whatever carries that link restarted — a tunnel's host process being updated or" >&2
		echo "   restarted, the box rebooting or sleeping. Check it is reachable and run the lane again." >&2
	fi
	return "$rc"
}

# `text` as a pwsh single-quoted literal: nothing inside is expanded, and only a quote needs escaping (doubled):
# pwsh reads ' and the curly and low single quotes all as one
pwsh_quoted() {
	local text="$1" q
	# shellcheck disable=SC1112 # the curly quotes are the characters escaped, not quoting
	for q in "'" '‘' '’' '‚' '‛'; do text="${text//$q/$q$q}"; done
	printf "'%s'" "$text"
}

# One pwsh script for the box, sent as the ssh command. The box's login shell is pwsh (an erebus agent's own SSH
# server); nothing here needs bash, cygwin or any POSIX tool on Windows. Every script stops at its first error
# and ends with an explicit exit, so ssh's status is the script's: pwsh exits 1 for an error that stopped it and
# 0 when it ran off the end, whatever the last native command returned.
win_pwsh() {
	win_ssh "\$ErrorActionPreference = 'Stop'; \$ProgressPreference = 'SilentlyContinue'
$1"
}

# Windows lane: sync the working tree (sans build artifacts) to the Windows box and test there.
# COPYFILE_DISABLE stops macOS tar from emitting ._ AppleDouble sidecars. Only what git would carry goes
# up, so the box keeps its own bin/obj from run to run.
#
# The box answers ssh with pwsh: an erebus agent's internal SSH server, as SYSTEM. Its environment is the
# service's, so the session's own lines are few:
#
#   PATH        an ssh session's PATH lacks what installers added after the agent started: dotnet, and the
#               python3, node and cargo (C:\tools\python, C:\tools\node, C:\tools\cargo, with rustup's
#               toolchains in C:\tools\rustup) the Styx.md docs test runs and fails without
#   NuGet/APPDATA  a fabricated profile outside the system profile, so a re-imaged box or a profile reset
#               never takes the package cache with it, and NuGet never composes a path from an empty value
#   MSBuild     worker nodes stay alive and hold output DLLs open, so the next run fails MSB3027
run_windows() {
	if [ -z "$WIN_HOST" ]; then
		echo "── Windows tests: skipped (no HYDRA_WINDOWS_TEST_HOST) ───────────"
		echo "   WinKeyResolver's ToUnicodeEx tests and ProcessLock's file locking need a real Windows" >&2
		echo "   box; they self-skip in the mac lane, so this run does not cover them. Set" >&2
		echo "   HYDRA_WINDOWS_TEST_HOST to an ssh host whose login shell is pwsh 7, with the .NET SDK, to include them." >&2
		return $LANE_SKIPPED
	fi

	local refusal
	refusal="$(win_dir_refusal "$WIN_DIR")"
	if [ -n "$refusal" ]; then
		echo "── Windows tests: FAILED ──────────────────────────────────────────"
		echo "   HYDRA_WINDOWS_TEST_PATH '$WIN_DIR' $refusal: the sync deletes all but bin, obj and test-output in it." >&2
		return 1
	fi

	# the probe both proves the box is there and that its shell is pwsh 7: any other shell prints the line
	# unexpanded (or fails), and quoting every command below for pwsh would then be wrong
	local probe
	if ! probe="$(ssh -o BatchMode=yes -o ConnectTimeout=10 "$WIN_HOST" 'echo "edition=$($PSVersionTable.PSEdition)"' 2>/dev/null)"; then
		echo "── Windows tests: FAILED ──────────────────────────────────────────"
		echo "   HYDRA_WINDOWS_TEST_HOST names '$WIN_HOST', which is not reachable over ssh." >&2
		echo "   Naming a box is a claim that it is there, so this is a failure and not a skip." >&2
		return 1
	fi
	if [ "$(printf '%s' "$probe" | tr -d '\r')" != "edition=Core" ]; then
		echo "── Windows tests: FAILED ──────────────────────────────────────────"
		echo "   '$WIN_HOST' answered the shell probe with '$probe', not pwsh 7: the lane runs every command" >&2
		echo "   on the box as pwsh, so its ssh login shell must be pwsh 7 (an erebus agent's SSH server is)." >&2
		return 1
	fi

	local dir remote_archive
	dir="$(pwsh_quoted "$WIN_DIR")"
	remote_archive="$(pwsh_quoted "$WIN_DIR.sync.tgz")"
	echo "── Windows tests (synced to $WIN_HOST:$WIN_DIR) ───────────────────"
	# Each step checks itself. run_lane clears errexit so it can read the lane's exit code, and that
	# clearing reaches in here — so an unchecked command would let a FAILED SYNC report a green lane
	# against whatever tree the box happens to still be holding from the last run.
	#
	# The archive goes up on stdin into a FILE, written by .NET's own stream copy (a pwsh pipeline would decode
	# it as text), and the byte count is checked before extracting.
	# --no-xattrs: macOS's provenance xattrs become pax headers that bsdtar warns about once per file, burying
	# the line that says what went wrong.
	# -m on extract: files land with the time of the sync, not their original mtimes. An edit that kept an
	# old mtime (a checkout, a stash pop, an editor preserving times) would otherwise look older than the
	# box's last build, and MSBuild would skip compiling it and test the previous code.
	# What goes up is what git would: tracked files that still exist plus new ones, never anything ignored
	# (bin, obj, test-output, HydraWebConfig's node_modules). Tests/Setup/TestLog.FindSolutionRoot needs a
	# .sln + a .git dir to locate the test-output folder, so an empty .git marker is made after extracting.
	local archive size
	archive="$(mktemp)"
	# Safe beside run_lane's own RETURN trap: this function runs in the left-hand subshell of run_lane's
	# pipeline, so a trap set here never reaches the shell run_lane returns in.
	# shellcheck disable=SC2064 # $archive must expand NOW, not when the trap fires.
	trap "rm -f '$archive'" RETURN
	git ls-files -z --cached --others --exclude-standard \
		| while IFS= read -r -d '' f; do [ ! -e "$f" ] || printf '%s\0' "$f"; done \
		| COPYFILE_DISABLE=1 tar czf "$archive" --no-xattrs --null -T - || return 1
	size="$(wc -c < "$archive" | tr -d ' ')"
	if ! win_pwsh "[IO.Directory]::CreateDirectory($dir) | Out-Null
\$out = [IO.File]::Create($remote_archive)
try { [Console]::OpenStandardInput().CopyTo(\$out) } finally { \$out.Dispose() }
exit 0" < "$archive"; then
		win_pwsh "Remove-Item -LiteralPath $remote_archive -Force -ErrorAction SilentlyContinue" 2>/dev/null || true
		return 1
	fi
	# Every file but the box's own bin, obj and test-output is deleted before extracting, so a file deleted
	# here is gone there too (the SDK's globbing would still compile it), and a deleted project's build output
	# goes with it. Nothing is renamed: Windows refuses to rename a tree with just-built output in it while
	# Defender or an exiting test host still has a file open. Windows' own tar.exe (bsdtar) extracts.
	# The archive is removed on the box whether or not it arrived whole and extracted.
	win_pwsh "\$root = $dir; \$archive = $remote_archive
try {
	\$got = (Get-Item -LiteralPath \$archive).Length
	if (\$got -ne $size) { [Console]::Error.WriteLine(\"sync: $size bytes sent, \$got arrived\"); exit 1 }
	# what the sync keeps: a bin or obj directory, the top-level test-output, and everything under them
	function Test-Kept([string] \$path) {
		\$rel = [IO.Path]::GetRelativePath(\$root, \$path) -split '[\\\\/]'
		if (\$rel[0] -eq 'test-output') { return \$true }
		return [bool](\$rel | Where-Object { \$_ -eq 'bin' -or \$_ -eq 'obj' })
	}
	# every file outside what is kept, walked without descending into it; collected before anything is removed
	function Get-Unkept([string] \$dir) {
		foreach (\$item in Get-ChildItem -LiteralPath \$dir -Force) {
			if (Test-Kept \$item.FullName) { continue }
			if (\$item.PSIsContainer) { Get-Unkept \$item.FullName } else { \$item }
		}
	}
	@(Get-Unkept \$root) | Remove-Item -Force
	# empty directories, deepest first
	function Remove-EmptyDirs {
		@(Get-ChildItem -LiteralPath \$root -Recurse -Directory -Force) | Sort-Object { \$_.FullName.Length } -Descending |
			Where-Object { -not (Get-ChildItem -LiteralPath \$_.FullName -Force) } | Remove-Item -Force
	}
	Remove-EmptyDirs
	& \"\$env:SystemRoot\\System32\\tar.exe\" -xzmf \$archive -C \$root
	if (\$LASTEXITCODE -ne 0) { exit \$LASTEXITCODE }
	# after the extract, a bin or obj with nothing synced beside it in its parent's tree is a deleted project's output
	\$orphans = @(Get-ChildItem -LiteralPath \$root -Recurse -Directory -Force |
		Where-Object { (\$_.Name -eq 'bin' -or \$_.Name -eq 'obj') -and -not (Test-Kept \$_.Parent.FullName) } |
		Where-Object { -not (Get-Unkept \$_.Parent.FullName | Select-Object -First 1) })
	\$orphans | Remove-Item -Recurse -Force
	Remove-EmptyDirs
	[IO.Directory]::CreateDirectory((Join-Path \$root '.git')) | Out-Null
} finally {
	Remove-Item -LiteralPath \$archive -Force -ErrorAction SilentlyContinue
}
exit 0" || return 1

	local filter=""
	[ -z "$WIN_FILTER" ] || filter="--filter $(pwsh_quoted "$WIN_FILTER")"
	win_pwsh "\$env:Path = (@(\$env:Path, \"\$env:ProgramFiles\\dotnet\", 'C:\\tools\\python', 'C:\\tools\\node', 'C:\\tools\\cargo\\bin') -join ';')
\$env:CARGO_HOME = 'C:\\tools\\cargo'
\$env:RUSTUP_HOME = 'C:\\tools\\rustup'
\$env:NUGET_PACKAGES = $(pwsh_quoted "$WIN_NUGET")
\$env:USERPROFILE = $(pwsh_quoted "$WIN_PROFILE")
\$env:APPDATA = $(pwsh_quoted "$WIN_PROFILE\\AppData\\Roaming")
\$env:LOCALAPPDATA = $(pwsh_quoted "$WIN_PROFILE\\AppData\\Local")
\$env:MSBUILDDISABLENODEREUSE = '1'
\$env:MSBUILDTERMINALLOGGER = 'off'
foreach (\$d in \$env:NUGET_PACKAGES, \$env:APPDATA, \$env:LOCALAPPDATA) { [IO.Directory]::CreateDirectory(\$d) | Out-Null }
Set-Location -LiteralPath $dir
'==> building'
dotnet build Hydra.sln -v q --nologo
if (\$LASTEXITCODE -ne 0) { exit \$LASTEXITCODE }
'==> running tests'
dotnet test Hydra.sln --no-build --nologo $filter
exit \$LASTEXITCODE"
}

# ── the runner's own oracles ────────────────────────────────────────────────────────────────────
#
# A claim about run_lane goes HERE, with a control that fails when the claim stops being true. This
# exists because the first version of run_lane was completely broken — errexit was restored before the
# greps, so a grep finding nothing killed the function at its first check and no verdict was ever
# printed — and ten hand-run controls passed against it anyway.
#
# EACH CONTROL RUNS IN ITS OWN PROCESS, and that is not a stylistic choice. Bash ignores `set -e`
# inside any context where errexit is already being suppressed, and reading a function's status
# requires such a context — `if ! f`, `f || rc=$?`, even `( set -e; f ) || rc=$?` all suppress it, and
# an explicit `set -e` in there does NOT undo the suppression. So an in-process harness cannot
# reproduce how the case item below actually calls a lane, and it was that gap the broken version hid
# in. One control, one `bash "$0"`, one exit code to compare.
# shellcheck disable=SC1003,SC1112 # the Windows paths' trailing backslashes and the curly quote are inputs, not syntax
selftest_case() {
	case "$1" in
		clean)    echo "Passed!  - Failed: 0, Passed: 10, Total: 10" ;;
		abort0)   echo "Passed!  - Failed: 0, Passed: 5, Total: 10"; echo "Test Run Aborted." ;;
		crash)    echo "Test host process crashed" ;;
		cancel)   echo "test run canceled." ;;
		nofilter) echo "No test matches the given testcase filter" ;;
		emptylog) : ;;
		fail1)    echo "Failed!  - Failed: 3"; return 1 ;;
		skip)     echo "nothing to run here"; return "$LANE_SKIPPED" ;;
		skipquiet) return "$LANE_SKIPPED" ;;
		# BASHPID, not $$: the lane runs in the pipeline's left-hand subshell, and killing the whole
		# script instead would take run_lane with it and prove nothing about how it judges a dead lane.
		sigkill)  kill -9 "$BASHPID" ;;
		# The shape that got through review: a lane whose EARLY step fails and whose later steps would
		# still print a clean summary. run_lane clears errexit for the lane body, so only the step's own
		# check can catch this.
		syncfail) echo "==> sync"; false || return 1; echo "Passed!  - Failed: 0, Passed: 10, Total: 10" ;;
		# a dropped link must name itself and still fail the lane
		# a box whose shell is not pwsh is refused before anything is sent: every command is quoted for pwsh
		winprobe)
			# shellcheck disable=SC2016 # the line a shell that is not pwsh prints, unexpanded
			ssh() { echo 'edition=$($PSVersionTable.PSEdition)'; }
			WIN_HOST=box run_windows ;;
		# a single quote inside a pwsh literal is doubled, so nothing breaks out of it
		winquoting) pwsh_quoted "it's" ;;
		winsmartquoting) pwsh_quoted "it’s" ;;
		sshdrop)
			ssh() { echo "Connection to localhost closed by remote host." >&2; return 255; }
			WIN_HOST=box win_ssh true ;;
		# a path the sync must never delete is refused before anything reaches the box
		windrive|windriveslash|winshallow|winrelative|windriverel|windotdot|winunc|winlongpath|winquote|winsmartquote|winslash|wincygdrive|windir|wintrailingdots|wintrailingdot|wintrailingspace|windevice|windevicedot)
			local dir
			case "$1" in
				windrive) dir='C:' ;;
				windriveslash) dir='C:\' ;;
				winshallow) dir='C:\tmp' ;;
				winrelative) dir='tmp\hydra' ;;
				windriverel) dir='C:tmp\hydra' ;;
				windotdot) dir='C:\tmp\..\hydra' ;;
				winunc) dir='\\x\y\z' ;;
				winlongpath) dir='\\?\C:\tmp\hydra' ;;
				winquote) dir="C:\\tmp\\it's" ;;
				winsmartquote) dir="C:\\tmp\\it’s" ;;
				winslash) dir='C:/tmp/hydra' ;;
				wincygdrive) dir=/cygdrive/c/tmp/hydra ;;
				windir) dir='C:\tmp\hydra\' ;;
				wintrailingdots) dir='C:\tmp\...' ;;
				wintrailingdot) dir='C:\tmp\hydra.' ;;
				wintrailingspace) dir='C:\tmp\ ' ;;
				windevice) dir='C:\tmp\nul' ;;
				windevicedot) dir='C:\tmp\COM1.txt' ;;
			esac
			ssh() { echo "ssh reached" >&2; return 255; }
			WIN_HOST=box WIN_DIR="$(normalise_win_dir "$dir")" run_windows ;;
		*) echo "unknown selftest case: $1" >&2; return 2 ;;
	esac
}

run_selftest() {
	local fails=0 name want_rc want
	echo "── runner self-test (each control in its own process) ─────────────"
	while read -r name want_rc want; do
		[ -z "$name" ] && continue
		local out rc=0
		out="$(bash "$0" --selftest-case "$name" 2>&1)" || rc=$?
		if [ "$rc" -ne "$want_rc" ] || ! printf '%s' "$out" | grep -q "$want"; then
			echo "   FAIL $name: wanted rc=$want_rc and /$want/, got rc=$rc" >&2
			printf '%s\n' "$out" | sed 's/^/        /' >&2
			fails=$((fails + 1))
		else
			echo "   ok   $name"
		fi
	done <<-CASES
		clean     0 passed
		abort0    1 died mid-run
		crash     1 died mid-run
		cancel    1 died mid-run
		nofilter  1 matched no tests
		emptylog  0 passed
		fail1     1 FAILED
		skip      0 skipped
		skipquiet 0 skipped
		sigkill   1 FAILED
		syncfail  1 FAILED
		sshdrop   1 ssh link to box dropped
		windrive      1 'C:' must be an absolute path on a drive
		windriveslash 1 is a drive root
		winshallow    1 tmp' must be at least two
		winrelative   1 must be an absolute path on a drive
		windriverel   1 must be an absolute path on a drive
		windotdot     1 must not contain . or ..
		winunc        1 must not start with
		winlongpath   1 must not start with
		winquote      1 letters, digits
		winsmartquote 1 letters, digits
		winslash      1 must use backslashes
		wincygdrive   1 must use backslashes
		windir        1 not reachable
		wintrailingdots  1 must not end a directory name
		wintrailingdot   1 must not end a directory name
		wintrailingspace 1 must not end a directory name
		windevice     1 must not name a Windows device
		windevicedot  1 must not name a Windows device
		winsmartquoting 0 'it’’s'
		winprobe      1 not pwsh 7
		winquoting    0 'it''s'
	CASES

	if [ "$fails" -ne 0 ]; then
		echo "── self-test: $fails control(s) FAILED — the gate cannot be trusted ──" >&2
		return 1
	fi
	echo "── self-test: passed ──"
}

case "${1:-default}" in
	--selftest-case) run_lane "$2" selftest_case "$2" ;;
	selftest) run_selftest ;;
	mac) run_lane mac run_mac ;;
	linux) run_lane linux run_linux ;;
	desktops) run_desktops ;;
	hyprland) run_lane hyprland run_hyprland ;;
	windows) run_lane windows run_windows ;;
	default) run_lane mac run_mac; run_lane linux run_linux ;;
	# The self-test first, and it costs about a second: everything below is judged by run_lane, so a
	# run_lane that cannot tell a crash from a pass makes every verdict after it worthless.
	all) run_selftest; run_lane mac run_mac; run_lane linux run_linux; run_desktops; run_lane hyprland run_hyprland; run_lane windows run_windows ;;
	*) echo "usage: $0 [mac|linux|desktops|hyprland|windows|default|all|selftest]" >&2; exit 2 ;;
esac
