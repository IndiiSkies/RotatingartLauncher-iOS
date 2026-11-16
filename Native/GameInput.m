#include "SDL_internal.h"
#include "events/SDL_keyboard_c.h"
#include "events/SDL_mouse_c.h"
#import <UIKit/UIKit.h>
#import <Metal/Metal.h>
#include <TargetConditionals.h>

// Use SDL's input state as well as its event queue. FNA polls both.
static const SDL_MouseID virtualMouse = 0x52414c;

static SDL_Window *GameWindow(void)
{
    SDL_Window *window = SDL_GL_GetCurrentWindow();
    if (!window) {
        window = SDL_GetKeyboardFocus();
    }
    return window ? window : SDL_GetMouseFocus();
}

SDL_DECLSPEC void *RAL_GameWindow(void)
{
    SDL_Window *window = GameWindow();
    if (!window) {
        return NULL;
    }
    return SDL_GetPointerProperty(SDL_GetWindowProperties(window),
        SDL_PROP_WINDOW_UIKIT_WINDOW_POINTER, NULL);
}

SDL_DECLSPEC bool RAL_DrawableSize(int *width, int *height)
{
    SDL_Window *window = GameWindow();
    return window && SDL_GetWindowSizeInPixels(window, width, height);
}

SDL_DECLSPEC bool RAL_SetTextInput(bool enabled)
{
    SDL_Window *window = GameWindow();
    if (!window) {
        return false;
    }
    return enabled ? SDL_StartTextInput(window) : SDL_StopTextInput(window);
}

SDL_DECLSPEC void RAL_SendBinding(int binding, bool down)
{
    SDL_Window *window = GameWindow();
    if (!window || binding == 0) {
        return;
    }
    if (binding < 0) {
        SDL_SendMouseButton(0, window, virtualMouse, (Uint8)-binding, down);
    } else {
        SDL_SendKeyboardKey(0, SDL_GLOBAL_KEYBOARD_ID, 0, (SDL_Scancode)binding, down);
    }
}

SDL_DECLSPEC void RAL_MovePointer(float x, float y, bool relative)
{
    SDL_Window *window = GameWindow();
    int width, height;
    if (!window || !SDL_GetWindowSize(window, &width, &height) || width <= 0 || height <= 0) {
        return;
    }
    if (relative) {
        float previousX, previousY;
        SDL_GetMouseState(&previousX, &previousY);
        x += previousX / width;
        y += previousY / height;
    }
    SDL_SendMouseMotion(0, window, virtualMouse, false,
        SDL_clamp(x * width, 0.0f, (float)(width - 1)),
        SDL_clamp(y * height, 0.0f, (float)(height - 1)));
}

SDL_DECLSPEC int RAL_AutomaticRenderPercent(bool metal)
{
    return TARGET_OS_SIMULATOR ? (metal ? 100 : 50) : 75;
}

SDL_DECLSPEC bool RAL_MetalAvailable(void)
{
    id<MTLDevice> device = MTLCreateSystemDefaultDevice();
#if TARGET_OS_SIMULATOR
    if ([device supportsFamily:MTLGPUFamilyApple2]) {
        return true;
    }
#endif
    return [device supportsFamily:MTLGPUFamilyApple3];
}

double RAL_UIKitRenderScale(void)
{
    const char *value = SDL_GetHint("RAL_RENDER_SCALE");
    return value ? SDL_clamp(SDL_atof(value), 0.5, 1.0) : 1.0;
}

static Uint32 frameSerial;

SDL_DECLSPEC Uint32 RAL_FrameSerial(void)
{
    return frameSerial;
}

void RAL_MeasurePresent(void)
{
    frameSerial++;
    if (!SDL_GetHintBoolean("RAL_MEASURE_FRAMES", false)) {
        return;
    }

    static Uint64 start;
    static unsigned int frames;
    Uint64 now = SDL_GetTicksNS();
    if (!start || now - start > SDL_NS_PER_SECOND * 20) {
        start = now;
        frames = 0;
    }
    if (now - start >= SDL_NS_PER_SECOND * 5) {
        SDL_Log("RAL: %.1f frame submissions/sec (%u in %.2f s)",
            frames * (double)SDL_NS_PER_SECOND / (now - start), frames,
            (now - start) / (double)SDL_NS_PER_SECOND);
        start = now;
        frames = 0;
    }
    frames++;
}
