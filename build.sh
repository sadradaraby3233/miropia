#!/usr/bin/env bash
# OpenWorld build worker (Linux / macOS; also runs under Git Bash or WSL on
# Windows — for plain Windows use build.bat instead).
#
# Interactive, in plain numbered menus:
#   1. Checks for the .NET 8 SDK (the C# toolchain this game needs).
#      If it is missing, offers to install it into ~/.dotnet (no sudo,
#      nothing system-wide) and verifies the install before continuing.
#   2. Then asks what to do:
#        - Check the code       (restore + build the whole solution)
#        - Check + run tests    (build, then run the dependency-free test suite)
#        - Build the game       (publish a ready-to-run copy, see below)
#        - Both, then quit
#
# "Build the game" publishes into dist/OpenWorld/ in the layout the game
# itself looks for at startup:
#   dist/OpenWorld/OpenWorld.Client     the game (self-contained, no .NET needed to play)
#   dist/OpenWorld/sounds/              the sound library (or sounds.owv, your choice)
#   dist/OpenWorld/server/              world data (map, items, npcs, recipes)
#   dist/OpenWorld/host/OpenWorld.Server  a dedicated server, with its own server/ data
#   dist/OpenWorld/readme.txt, changelog.txt
#
# Nothing here needs root. Re-running is safe: outputs are overwritten,
# downloads are skipped when already present.

set -u
cd "$(dirname "$0")"

SOLUTION="src/OpenWorld.sln"
CLIENT_PROJECT="src/OpenWorld.Client/OpenWorld.Client.csproj"
SERVER_PROJECT="src/OpenWorld.Server/OpenWorld.Server.csproj"
PACKER_PROJECT="src/OpenWorld.Packer/OpenWorld.Packer.csproj"
TEST_PROJECT="tests/OpenWorld.Tests/OpenWorld.Tests.csproj"
OUT_DIR="dist/OpenWorld"
DOTNET_CHANNEL="8.0"

say()  { printf '%s\n' "$*"; }
# Prompts go to stderr, answers into $ASK_RESULT. (Printing the prompt to
# stdout while callers captured it with $(...) once made every menu answer
# come back as "Choose 1-5: 1" and the menu looped forever — do not
# "simplify" this back.) On end-of-input ASK_RESULT is __EOF__ so loops
# can stop instead of spinning.
ask()  { printf '%s ' "$1" >&2; if read -r ASK_RESULT; then :; else ASK_RESULT="__EOF__"; fi; }

# ---------------------------------------------------------------- toolchain

have_dotnet8() {
    command -v dotnet >/dev/null 2>&1 || return 1
    dotnet --list-sdks 2>/dev/null | grep -q '^8\.' 
}

ensure_dotnet() {
    if have_dotnet8; then
        say "Found the .NET SDK:"
        dotnet --list-sdks | sed 's/^/  /'
        return 0
    fi

    say "The .NET 8 SDK (the C# compiler this game is built with) was not found."
    local answer
    ask "Install it now into your home folder (~/.dotnet, no admin rights needed)? [y/N]:"; answer="$ASK_RESULT"
    case "$answer" in
        y|Y|yes|YES) ;;
        *) say "Cannot build without it. Install .NET 8 yourself from https://dotnet.microsoft.com/download and run this script again."
           return 1 ;;
    esac

    local install_dir="$HOME/.dotnet"
    local script="$HOME/.cache/dotnet-install.sh"
    mkdir -p "$HOME/.cache"
    if [ ! -f "$script" ]; then
        say "Downloading the Microsoft install script..."
        if command -v curl >/dev/null 2>&1; then
            curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$script" || { say "Download failed. Check your connection and try again."; return 1; }
        elif command -v wget >/dev/null 2>&1; then
            wget -q https://dot.net/v1/dotnet-install.sh -O "$script" || { say "Download failed. Check your connection and try again."; return 1; }
        else
            say "Neither curl nor wget was found, so the SDK cannot be downloaded automatically."
            return 1
        fi
    fi
    say "Installing .NET $DOTNET_CHANNEL into $install_dir (this can take a few minutes)..."
    bash "$script" --channel "$DOTNET_CHANNEL" --install-dir "$install_dir" || { say "The install failed."; return 1; }

    export DOTNET_ROOT="$install_dir"
    export PATH="$install_dir:$PATH"

    if have_dotnet8; then
        say "Installed and verified:"
        dotnet --list-sdks | sed 's/^/  /'
        say "Note: this terminal knows where dotnet is now. For other terminals add this to your shell profile:"
        say "  export DOTNET_ROOT=\"\$HOME/.dotnet\"; export PATH=\"\$HOME/.dotnet:\$PATH\""
        return 0
    fi
    say "The install finished but dotnet still does not run. See the messages above."
    return 1
}

# ---------------------------------------------------------------- actions

do_check() {
    say "Restoring packages and building the whole solution..."
    dotnet build "$SOLUTION" -c Release || { say "BUILD FAILED — the messages above say what is wrong."; return 1; }
    say "Build succeeded: the code compiles."
    return 0
}

do_tests() {
    do_check || return 1
    say "Running the test suite..."
    dotnet run --project "$TEST_PROJECT" -c Release || { say "TESTS FAILED — the messages above say which check broke."; return 1; }
    say "All tests passed."
    return 0
}

detect_rid() {
    local os arch
    os=$(uname -s); arch=$(uname -m)
    case "$os" in
        Linux)
            case "$arch" in
                x86_64)        echo "linux-x64" ;;
                aarch64|arm64) echo "linux-arm64" ;;
                *) echo "" ;;
            esac ;;
        Darwin)
            case "$arch" in
                x86_64) echo "osx-x64" ;;
                arm64)  echo "osx-arm64" ;;
                *) echo "" ;;
            esac ;;
        *) echo "" ;;
    esac
}

copy_tree() { # from to
    rm -rf "$2"
    mkdir -p "$2"
    cp -R "$1"/. "$2"/
}

# Refresh shipped world files without purging data written by a previous run.
copy_world_data() (
    set -o pipefail
    local source="$1" target="$2" file relative
    mkdir -p "$target" || return 1
    find "$source" \( -type d \( -name players -o -name logs \) \) -prune -o \
        \( -name tempbans.dat -o -name permabans.dat \) -prune -o -type f -print0 |
    while IFS= read -r -d '' file; do
        relative="${file#"$source/"}"
        mkdir -p "$target/$(dirname "$relative")" && cp "$file" "$target/$relative" || exit 1
    done
)

do_build_game() {
    local rid
    rid=$(detect_rid)
    if [ -z "$rid" ]; then
        say "Could not tell what system this is ($(uname -s) $(uname -m)); cannot pick a publish target."
        return 1
    fi
    say "Building the game for $rid into $OUT_DIR/ ..."

    mkdir -p "$OUT_DIR"

    say "  Publishing the game..."
    dotnet publish "$CLIENT_PROJECT" -c Release -r "$rid" --self-contained true \
        -p:PublishSingleFile=true -o "$OUT_DIR" || { say "Publishing the game failed."; return 1; }

    say "  Publishing the dedicated server into $OUT_DIR/host/ ..."
    mkdir -p "$OUT_DIR/host"
    dotnet publish "$SERVER_PROJECT" -c Release -r "$rid" --self-contained true \
        -p:PublishSingleFile=true -o "$OUT_DIR/host" || { say "Publishing the server failed."; return 1; }

    say "  Copying world data (map, items, npcs, recipes)..."
    # Never ship source accounts/logs or delete accounts/logs in either output.
    if ! copy_world_data server "$OUT_DIR/server" || ! copy_world_data server "$OUT_DIR/host/server"; then
        say "Copying world data failed."
        return 1
    fi

    say "  Copying the manual and changelog..."
    cp dist/readme.txt "$OUT_DIR/readme.txt"
    cp dist/changelog.txt "$OUT_DIR/changelog.txt"

    # The sound pack: loose folder (just works) or the encrypted vault.
    local choice
    ask "Sounds: [1] copy the sounds folder (recommended), [2] also pack them into an encrypted sounds.owv, [3] no sounds: "; choice="$ASK_RESULT"
    case "$choice" in
        2)
            copy_tree client/sounds "$OUT_DIR/sounds"
            local pass
            ask "Passphrase for the sound vault (players will need it in OWV_PASSPHRASE): "; pass="$ASK_RESULT"; [ "$pass" = "__EOF__" ] && pass=""
            if [ -n "$pass" ]; then
                OWV_PASSPHRASE="$pass" dotnet run --project "$PACKER_PROJECT" -c Release -- pack client/sounds "$OUT_DIR/sounds.owv" \
                    || { say "Packing the sounds failed; the loose folder is still in place."; }
            else
                say "No passphrase given; skipping the vault. The loose sounds folder is in place."
            fi
            ;;
        3)
            say "Skipping sounds. NOTE: the game will start but warn that no sounds were found."
            ;;
        *)
            copy_tree client/sounds "$OUT_DIR/sounds"
            ;;
    esac

    say ""
    say "Done. The playable copy is in $OUT_DIR/:"
    say "  $OUT_DIR/OpenWorld.Client    start the game with this"
    say "  $OUT_DIR/host/OpenWorld.Server   run a dedicated server (set OPENWORLD_DATA_KEY first)"
    say "Two honest notes:"
    say "  - Sound prefers FMOD. If unavailable, the included stereo fallback plays loose Ogg and WAV sounds."
    say "  - Speech uses your screen reader (Prism) where available, with a built-in voice as fallback."
    return 0
}

# ---------------------------------------------------------------- main

say 'Miropia build worker'
say "======================"
ensure_dotnet || exit 1

while true; do
    say ""
    say "What would you like to do?"
    say "  1) Check the code (build only)"
    say "  2) Check the code and run the tests"
    say "  3) Build the game into $OUT_DIR/"
    say "  4) Check, test, then build the game"
    say "  5) Quit"
    ask "Choose 1-5:"; choice="$ASK_RESULT"
    case "$choice" in
        __EOF__) say ""; say "Input ended; quitting."; exit 0 ;;
        1) do_check ;;
        2) do_tests ;;
        3) do_build_game ;;
        4) do_tests && do_build_game ;;
        5) say "Bye."; exit 0 ;;
        *) say "Please enter a number from 1 to 5." ;;
    esac
done
