"""Compile the actual native scale functions against lightweight SDL hint stubs."""
from pathlib import Path
import subprocess
import tempfile

root = Path(__file__).resolve().parents[2]
source = (root / 'Native/GameInput.m').read_text()
functions = source[source.index('double RAL_UIKitRenderScale(void)'):source.index('static Uint32 frameSerial;')]
program = r'''
#include <assert.h>
#include <stdlib.h>
#include <string.h>
static const char *relative;
static const char *absolute;
static const char *native;
static const char *SDL_GetHint(const char *name) {
    if (strcmp(name, "RAL_RENDER_SCALE_ABSOLUTE") == 0) return absolute;
    if (strcmp(name, "RAL_RENDER_NATIVE_SCALE") == 0) return native;
    return relative;
}
static double SDL_atof(const char *text) { return strtod(text, NULL); }
#define SDL_clamp(x, low, high) ((x) < (low) ? (low) : (x) > (high) ? (high) : (x))
''' + functions + r'''
int main(void) {
    const char *invalid[] = {NULL, "", "0", "0.49", "3.01", "nan", "inf", "oops"};
    const char *custom[] = {"0.5", "1", "1.25", "3"};
    for (int base = 1; base <= 3; base++) {
        relative = "0.75";
        for (unsigned i = 0; i < sizeof(invalid) / sizeof(invalid[0]); i++) {
            absolute = invalid[i];
            assert(RAL_UIKitEffectiveScale(base) == base * 0.75);
        }
        for (unsigned i = 0; i < sizeof(custom) / sizeof(custom[0]); i++) {
            absolute = custom[i];
            assert(RAL_UIKitEffectiveScale(base) == strtod(custom[i], NULL));
        }
        absolute = NULL;
        relative = "0.5";
        assert(RAL_UIKitEffectiveScale(base) == base * 0.5);
        relative = "1";
        assert(RAL_UIKitEffectiveScale(base) == base);
    }
    native = "3";
    for (int base = 1; base <= 3; base++) {
        absolute = NULL;
        relative = "0.5";
        assert(RAL_UIKitEffectiveScale(base) == 1.5);
        relative = "0.75";
        assert(RAL_UIKitEffectiveScale(base) == 2.25);
        relative = "1";
        assert(RAL_UIKitEffectiveScale(base) == 3);
        absolute = "0.5";
        assert(RAL_UIKitEffectiveScale(base) == 0.5);
    }
    return 0;
}
'''
with tempfile.TemporaryDirectory(prefix='ral-scale-test-') as directory:
    test = Path(directory) / 'scale.c'
    test.write_text(program)
    executable = Path(directory) / 'scale'
    subprocess.run(['cc', '-std=c11', '-Wall', '-Wextra', '-Werror', str(test), '-o', str(executable)], check=True)
    subprocess.run([str(executable)], check=True)
print('PASS: percentage presets share native density across runtime flags; custom scaling stays absolute; legacy fallback is preserved.')
