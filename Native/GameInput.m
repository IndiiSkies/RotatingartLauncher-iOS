#include "SDL_internal.h"
#include "events/SDL_keyboard_c.h"
#include "events/SDL_mouse_c.h"
#import <UIKit/UIKit.h>
#import <Metal/Metal.h>
#include <mach/mach.h>
#include <os/proc.h>
#include <os/log.h>
#include <TargetConditionals.h>

static SDL_AtomicInt memoryTraceEnabled;

void RAL_LogMetalAllocation(const char *kind, Uint64 bytes, Uint32 width, Uint32 height, Uint32 flags)
{
    if (!SDL_GetAtomicInt(&memoryTraceEnabled) || bytes < 1024 * 1024 ||
        os_proc_available_memory() >= 256 * 1024 * 1024) {
        return;
    }

    os_log_with_type(OS_LOG_DEFAULT, OS_LOG_TYPE_DEFAULT,
        "RAL Metal allocation: %{public}s bytes=%{public}llu width=%{public}u height=%{public}u flags=%{public}x",
        kind, (unsigned long long)bytes, width, height, flags);
}

SDL_DECLSPEC void RAL_LogMemory(Uint64 managedLive, Uint64 managedAllocated, int fullCollections)
{
    SDL_SetAtomicInt(&memoryTraceEnabled, 1);
    task_vm_info_data_t vm = {0};
    mach_msg_type_number_t count = TASK_VM_INFO_COUNT;
    if (task_info(mach_task_self(), TASK_VM_INFO, (task_info_t)&vm, &count) != KERN_SUCCESS ||
        count < TASK_VM_INFO_REV1_COUNT) {
        return;
    }

    static id<MTLDevice> metal;
    static dispatch_once_t initialized;
    dispatch_once(&initialized, ^{ metal = MTLCreateSystemDefaultDevice(); });
    os_log_with_type(OS_LOG_DEFAULT, OS_LOG_TYPE_DEFAULT,
        "RAL memory MiB: footprint=%{public}llu headroom=%{public}llu managed=%{public}llu managedAllocated=%{public}llu metal=%{public}llu compressed=%{public}llu fullGC=%{public}d",
        (unsigned long long)(vm.phys_footprint >> 20),
        (unsigned long long)(os_proc_available_memory() >> 20),
        (unsigned long long)(managedLive >> 20),
        (unsigned long long)(managedAllocated >> 20),
        (unsigned long long)(metal.currentAllocatedSize >> 20),
        (unsigned long long)(vm.compressed >> 20),
        fullCollections);
}

// Use SDL's input state as well as its event queue. FNA polls both.
static const SDL_MouseID virtualMouse = 0x52414c;
static SDL_AtomicInt desktopInputSerial;

void RAL_RecordDesktopInput(void)
{
    SDL_AddAtomicInt(&desktopInputSerial, 1);
}

static bool SDLCALL ObserveDesktopInput(void *userdata, SDL_Event *event)
{
    SDL_MouseID mouse;
    switch (event->type) {
    case SDL_EVENT_KEY_DOWN:
        if (event->key.which != SDL_GLOBAL_KEYBOARD_ID) {
            RAL_RecordDesktopInput();
        }
        return true;
    case SDL_EVENT_MOUSE_MOTION:
        if (event->motion.xrel == 0 && event->motion.yrel == 0) {
            return true;
        }
        mouse = event->motion.which;
        break;
    case SDL_EVENT_MOUSE_BUTTON_DOWN:
        mouse = event->button.which;
        break;
    case SDL_EVENT_MOUSE_WHEEL:
        mouse = event->wheel.which;
        break;
    default:
        return true;
    }
    // UIKit reports genuine indirect pointer input at its source. SDL also
    // uses the global ID for game-generated cursor warps.
    if (mouse != SDL_GLOBAL_MOUSE_ID && mouse != virtualMouse &&
        mouse != SDL_TOUCH_MOUSEID && mouse != SDL_PEN_MOUSEID) {
        RAL_RecordDesktopInput();
    }
    return true;
}

SDL_DECLSPEC void RAL_ObserveDesktopInput(bool enabled)
{
    if (enabled) {
        SDL_AddEventWatch(ObserveDesktopInput, NULL);
    } else {
        SDL_RemoveEventWatch(ObserveDesktopInput, NULL);
    }
}

SDL_DECLSPEC Uint32 RAL_DesktopInputSerial(void)
{
    return (Uint32)SDL_GetAtomicInt(&desktopInputSerial);
}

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
    if (!enabled) {
        return SDL_StopTextInput(window);
    }
    UIWindow *uiWindow = (__bridge UIWindow *)SDL_GetPointerProperty(SDL_GetWindowProperties(window),
        SDL_PROP_WINDOW_UIKIT_WINDOW_POINTER, NULL);
    if (uiWindow && !uiWindow.isKeyWindow) {
        [uiWindow makeKeyWindow];
    }
    return SDL_StartTextInput(window);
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

static UIScreen *RAL_GameScreen(void)
{
    UIWindow *window=(__bridge UIWindow*)RAL_GameWindow();
    if(window.windowScene)return window.windowScene.screen;
    for(UIScene *scene in UIApplication.sharedApplication.connectedScenes)
        if([scene isKindOfClass:UIWindowScene.class] && scene.activationState==UISceneActivationStateForegroundActive)
            return ((UIWindowScene*)scene).screen;
    return nil;
}

SDL_DECLSPEC double RAL_HDRPotentialHeadroom(void)
{
#if TARGET_OS_SIMULATOR
    return 1.0;
#else
    UIScreen *screen=RAL_GameScreen();
    return screen ? screen.potentialEDRHeadroom : 1.0;
#endif
}

SDL_DECLSPEC double RAL_HDRCurrentHeadroom(void)
{
    UIScreen *screen=RAL_GameScreen();
    return screen ? screen.currentEDRHeadroom : 1.0;
}

SDL_DECLSPEC double RAL_NativeScreenScale(void)
{
    UIScreen *screen = RAL_GameScreen() ?: UIScreen.mainScreen;
    return screen ? screen.nativeScale : 1.0;
}

double RAL_UIKitRenderScale(void)
{
    const char *value = SDL_GetHint("RAL_RENDER_SCALE");
    return value ? SDL_clamp(SDL_atof(value), 0.5, 1.0) : 1.0;
}

double RAL_UIKitEffectiveScale(double screenScale)
{
    const char *value = SDL_GetHint("RAL_RENDER_SCALE_ABSOLUTE");
    double absolute = value ? SDL_atof(value) : 0;
    if (absolute >= 0.5 && absolute <= 3.0) return absolute;
    value = SDL_GetHint("RAL_RENDER_NATIVE_SCALE");
    double nativeScale = value ? SDL_atof(value) : 0;
    // FNA's high-density window flag can differ between managed runtimes.
    // Launcher percentages are relative to the same physical screen in both.
    if (nativeScale >= 1.0 && nativeScale <= 4.0) screenScale = nativeScale;
    return screenScale * RAL_UIKitRenderScale();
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
