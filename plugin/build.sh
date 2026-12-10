#!/bin/sh
# Runs the unit tests and builds AnimStance.dll (32-bit) with mingw-w64.
set -e
cd "$(dirname "$0")"
g++ -std=c++17 -O1 -Wall -Wextra -fsanitize=address,undefined -o /tmp/as_core_test tests/test_core.cpp src/core.cpp
/tmp/as_core_test
g++ -std=c++17 -O1 -Wall -Wextra -fsanitize=address,undefined -o /tmp/as_patch_test tests/test_patch.cpp src/patch.cpp
/tmp/as_patch_test ../Data/meshes/actors/character/animations/OpenAnimationReplacer
mkdir -p build
i686-w64-mingw32-g++ -std=c++17 -O2 -Wall -Wextra -fno-exceptions -fno-rtti -shared -static -static-libgcc -static-libstdc++ \
    -o build/AnimStance.dll src/core.cpp src/game.cpp src/render.cpp src/plugin.cpp -lgdi32 -luser32 -s
echo "built build/AnimStance.dll"
