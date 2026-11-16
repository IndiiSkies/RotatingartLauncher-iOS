#include "SDL_internal.h"
#include "events/SDL_keyboard_c.h"
#include "events/SDL_mouse_c.h"
#import <UIKit/UIKit.h>

// Use SDL's input state as well as its event queue. FNA polls both.
static const SDL_MouseID virtualMouse = 0x52414c;

static SDL_Window *GameWindow(void)
{
    return SDL_GL_GetCurrentWindow();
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
