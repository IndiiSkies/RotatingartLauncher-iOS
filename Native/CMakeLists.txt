cmake_minimum_required(VERSION 3.22)
project(RALNative C OBJC)
set(CMAKE_POLICY_VERSION_MINIMUM 3.5)
if(POLICY CMP0135)
    cmake_policy(SET CMP0135 NEW)
endif()
include(FetchContent)

set(BUILD_SHARED_LIBS OFF CACHE BOOL "" FORCE)
set(SDL_SHARED OFF CACHE BOOL "" FORCE)
set(SDL_STATIC ON CACHE BOOL "" FORCE)
set(SDL_TEST_LIBRARY OFF CACHE BOOL "" FORCE)
set(SDL_HIDAPI_LIBUSB OFF CACHE BOOL "" FORCE)

FetchContent_Declare(SDL3
    URL https://codeload.github.com/libsdl-org/SDL/tar.gz/34d01537af0ec3944ac90db857ec3a636d729284)
FetchContent_Declare(FAudio
    URL https://codeload.github.com/FNA-XNA/FAudio/tar.gz/0c423758079863fc3044ba26dd00fc89c41f469e)
FetchContent_Declare(FNA3D
    URL https://codeload.github.com/FNA-XNA/FNA3D/tar.gz/d01538ee92e68734dcd7812067da6aa2d5861e4d
    SOURCE_SUBDIR ral-deferred)
FetchContent_Declare(MojoShader
    URL https://codeload.github.com/icculus/mojoshader/tar.gz/ad5dff84830c2863c841f4b1f4e3df78c705b383
    SOURCE_SUBDIR ral-deferred)
FetchContent_Declare(Theorafile
    URL https://codeload.github.com/FNA-XNA/Theorafile/tar.gz/70fef0f8f38727da61039a23c7003f481f583e1c)
FetchContent_MakeAvailable(SDL3 FAudio FNA3D MojoShader Theorafile)
target_sources(SDL3-static PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/GameInput.m")
set_source_files_properties("${CMAKE_CURRENT_SOURCE_DIR}/GameInput.m" PROPERTIES COMPILE_OPTIONS "-fobjc-arc")
# Trace backing allocations in SDL's Metal driver, including resources that SDL
# creates when cycling a buffer or texture already referenced by a command buffer.
set(sdl_metal "${sdl3_SOURCE_DIR}/src/gpu/metal/SDL_gpu_metal.m")
file(READ "${sdl_metal}" metal_source)
if(NOT metal_source MATCHES "RAL_LogMetalAllocation")
    set(texture_anchor "    metalTexture = (MetalTexture *)SDL_calloc")
    set(buffer_anchor "    metalBuffer = SDL_calloc")
    set(uniform_anchor "    uniformBuffer = SDL_calloc")
    foreach(anchor IN ITEMS "${texture_anchor}" "${buffer_anchor}" "${uniform_anchor}")
        string(FIND "${metal_source}" "${anchor}" offset)
        if(offset EQUAL -1)
            message(FATAL_ERROR "SDL Metal allocation sites changed; update the diagnostic patch")
        endif()
    endforeach()
    string(REPLACE "#include \"SDL_internal.h\"" "#include \"SDL_internal.h\"\nextern void RAL_LogMetalAllocation(const char *, Uint64, Uint32, Uint32, Uint32);" metal_source "${metal_source}")
    string(REPLACE "${texture_anchor}" [=[    RAL_LogMetalAllocation((createinfo->usage & (SDL_GPU_TEXTUREUSAGE_COLOR_TARGET | SDL_GPU_TEXTUREUSAGE_DEPTH_STENCIL_TARGET))
        ? "render-target" : "texture", texture.allocatedSize, createinfo->width, createinfo->height, createinfo->usage);
    metalTexture = (MetalTexture *)SDL_calloc]=] metal_source "${metal_source}")
    string(REPLACE "${buffer_anchor}" [=[    RAL_LogMetalAllocation((resourceOptions & MTLResourceStorageModeMask) == MTLResourceStorageModePrivate
        ? "gpu-buffer" : "transfer-buffer", bufferHandle.allocatedSize, size, 0, (Uint32)resourceOptions);
    metalBuffer = SDL_calloc]=] metal_source "${metal_source}")
    string(REPLACE "${uniform_anchor}" [=[    RAL_LogMetalAllocation("uniform-buffer", bufferHandle.allocatedSize, size, 0, 0);
    uniformBuffer = SDL_calloc]=] metal_source "${metal_source}")
    file(WRITE "${sdl_metal}" "${metal_source}")
endif()
# A15 and newer can store eligible sampled textures at reduced precision.
# Keep render targets and small sprites on the normal Metal path.
file(READ "${sdl_metal}" metal_source)
if(NOT metal_source MATCHES "RAL_COMPRESS_TEXTURES")
    set(texture_creation "    texture = [renderer->device newTextureWithDescriptor:textureDescriptor];")
    string(FIND "${metal_source}" "${texture_creation}" texture_creation_index)
    if(texture_creation_index EQUAL -1)
        message(FATAL_ERROR "SDL Metal texture creation changed")
    endif()
    string(REPLACE "${texture_creation}" [=[#if TARGET_OS_IOS && !TARGET_OS_SIMULATOR
    if (SDL_GetHintBoolean("RAL_COMPRESS_TEXTURES", false) &&
        createinfo->type == SDL_GPU_TEXTURETYPE_2D &&
        createinfo->usage == SDL_GPU_TEXTUREUSAGE_SAMPLER &&
        textureDescriptor.pixelFormat == MTLPixelFormatRGBA8Unorm &&
        (Uint64)createinfo->width * createinfo->height >= 16384 &&
        [renderer->device supportsFamily:MTLGPUFamilyApple8]) {
        textureDescriptor.compressionType = MTLTextureCompressionTypeLossy;
    }
#endif
    texture = [renderer->device newTextureWithDescriptor:textureDescriptor];
#if TARGET_OS_IOS && !TARGET_OS_SIMULATOR
    if (!texture && textureDescriptor.compressionType == MTLTextureCompressionTypeLossy) {
        textureDescriptor.compressionType = MTLTextureCompressionTypeLossless;
        texture = [renderer->device newTextureWithDescriptor:textureDescriptor];
    }
#endif]=] metal_source "${metal_source}")
    file(WRITE "${sdl_metal}" "${metal_source}")
endif()
# FNA finds Content relative to SDL_GetBasePath on iOS. Let the app select
# the imported game's directory for the session, even after SDL caches its own path.
set(sdl_filesystem "${sdl3_SOURCE_DIR}/src/filesystem/SDL_filesystem.c")
file(READ "${sdl_filesystem}" filesystem_source)
if(NOT filesystem_source MATCHES "RAL_GAME_ROOT")
    set(base_path_entry "const char *SDL_GetBasePath(void)\n{")
    string(FIND "${filesystem_source}" "${base_path_entry}" base_path_index)
    if(base_path_index EQUAL -1)
        message(FATAL_ERROR "SDL_GetBasePath changed; update the game root patch")
    endif()
    string(REPLACE "${base_path_entry}"
        "${base_path_entry}\n    const char *game_path = SDL_GetHint(\"RAL_GAME_ROOT\");\n    if (game_path && *game_path) {\n        return game_path;\n    }"
        filesystem_source "${filesystem_source}")
    file(WRITE "${sdl_filesystem}" "${filesystem_source}")
endif()
# Use the same scale for the UIKit surface and SDL's reported pixel size.
function(patch_sdl_render_scale path anchor)
    file(READ "${path}" source)
    if(source MATCHES "RAL_UIKitEffectiveScale")
        return()
    endif()
    if(source MATCHES "RAL_UIKitRenderScale")
        string(REPLACE "extern double RAL_UIKitRenderScale(void);" "extern double RAL_UIKitEffectiveScale(double);" source "${source}")
        string(REPLACE "scale *= RAL_UIKitRenderScale();" "scale = RAL_UIKitEffectiveScale(scale);" source "${source}")
        file(WRITE "${path}" "${source}")
        return()
    endif()
    string(FIND "${source}" "${anchor}" anchor_index)
    if(anchor_index EQUAL -1)
        message(FATAL_ERROR "SDL UIKit scaling changed in ${path}")
    endif()
    string(REPLACE "${anchor}" "extern double RAL_UIKitEffectiveScale(double);\n        scale = RAL_UIKitEffectiveScale(scale);\n        ${anchor}" source "${source}")
    file(WRITE "${path}" "${source}")
endfunction()
set(sdl_uikit "${sdl3_SOURCE_DIR}/src/video/uikit")
patch_sdl_render_scale("${sdl_uikit}/SDL_uikitopengles.m" "context = [[SDLEAGLContext alloc] initWithAPI:api sharegroup:sharegroup];")
patch_sdl_render_scale("${sdl_uikit}/SDL_uikitmetalview.m" "metalview = [[SDL_uikitmetalview alloc] initWithFrame:data.uiwindow.bounds")
patch_sdl_render_scale("${sdl_uikit}/SDL_uikitwindow.m" "*w = (int)(size.width * scale);")

# UIKit can receive a physical key before GameController registers the device.
set(sdl_input_view "${sdl_uikit}/SDL_uikitview.m")
file(READ "${sdl_input_view}" input_view_source)
if(NOT input_view_source MATCHES "RAL_RecordDesktopInput")
    set(press_handler [=[- (void)pressesBegan:(NSSet<UIPress *> *)presses withEvent:(UIPressesEvent *)event
{
    if (!SDL_HasKeyboard()) {
        for (UIPress *press in presses) {]=])
    string(FIND "${input_view_source}" "${press_handler}" press_handler_index)
    if(press_handler_index EQUAL -1)
        message(FATAL_ERROR "SDL UIKit physical keyboard handler changed")
    endif()
    string(REPLACE "${press_handler}" "${press_handler}
            if (press.key) {
                extern void RAL_RecordDesktopInput(void);
                RAL_RecordDesktopInput();
            }" input_view_source "${input_view_source}")
    file(WRITE "${sdl_input_view}" "${input_view_source}")
endif()
if(NOT input_view_source MATCHES "RAL_PHYSICAL_POINTER")
    foreach(pointer_event IN ITEMS
        "SDL_SendMouseMotion(0, sdlwindow, SDL_GLOBAL_MOUSE_ID, false, point.x, point.y);"
        "SDL_SendMouseMotion(0, sdlwindow, SDL_GLOBAL_MOUSE_ID, false, locationInView.x, locationInView.y);"
        "SDL_SendMouseButton(UIKit_GetEventTimestamp([touch timestamp]), sdlwindow, SDL_GLOBAL_MOUSE_ID, button, true);")
        string(FIND "${input_view_source}" "${pointer_event}" pointer_event_index)
        if(pointer_event_index EQUAL -1)
            message(FATAL_ERROR "SDL UIKit indirect pointer handler changed")
        endif()
        string(REPLACE "${pointer_event}"
            "{ extern void RAL_RecordDesktopInput(void); RAL_RecordDesktopInput(); ${pointer_event} } /* RAL_PHYSICAL_POINTER */"
            input_view_source "${input_view_source}")
    endforeach()
    file(WRITE "${sdl_input_view}" "${input_view_source}")
endif()

# Keep SDL's keyboard responder attached and focusable even though the game
# draws its own text field. A hidden zero-size UIKit field can accept a
# responder request without presenting the keyboard.
set(sdl_keyboard "${sdl_uikit}/SDL_uikitviewcontroller.m")
file(READ "${sdl_keyboard}" keyboard_source)
if(NOT keyboard_source MATCHES "RAL_KEYBOARD_RESPONDER")
    set(keyboard_anchor "textField.hidden = YES;")
    string(FIND "${keyboard_source}" "${keyboard_anchor}" keyboard_index)
    if(keyboard_index EQUAL -1)
        message(FATAL_ERROR "SDL UIKit keyboard responder changed")
    endif()
    string(REPLACE "${keyboard_anchor}" [=[// RAL_KEYBOARD_RESPONDER
    textField.frame = CGRectMake(0, 0, 1, 1);
    textField.alpha = 0.02;
    textField.accessibilityElementsHidden = YES;]=] keyboard_source "${keyboard_source}")
    file(WRITE "${sdl_keyboard}" "${keyboard_source}")
endif()

# Simulator exposes a Metal capability set similar to Apple2. Terraria uses
# the FNA3D feature subset and does not require SDL's normal Apple3 baseline.
set(sdl_metal "${sdl3_SOURCE_DIR}/src/gpu/metal/SDL_gpu_metal.m")
file(READ "${sdl_metal}" metal_source)
if(NOT metal_source MATCHES "RAL_SIMULATOR_METAL")
    set(family_check "hasHardwareSupport = [device supportsFamily:MTLGPUFamilyApple3];")
    string(FIND "${metal_source}" "${family_check}" family_index)
    if(family_index EQUAL -1)
        message(FATAL_ERROR "SDL Metal hardware check changed")
    endif()
    string(REPLACE "${family_check}" [=[hasHardwareSupport = [device supportsFamily:MTLGPUFamilyApple3];
#if TARGET_OS_SIMULATOR // RAL_SIMULATOR_METAL
            hasHardwareSupport |= [device supportsFamily:MTLGPUFamilyApple2];
#endif]=] metal_source "${metal_source}")
    file(WRITE "${sdl_metal}" "${metal_source}")
endif()

file(COPY "${mojoshader_SOURCE_DIR}/" DESTINATION "${fna3d_SOURCE_DIR}/MojoShader")
# With SDL3, the UIKit drawable is exposed as window properties. Binding
# framebuffer 0 on iOS does not draw into the EAGL view.
set(fna3d_opengl "${fna3d_SOURCE_DIR}/src/FNA3D_Driver_OpenGL.c")
file(READ "${fna3d_opengl}" opengl_source)
if(NOT opengl_source MATCHES "SDL_PROP_WINDOW_UIKIT_OPENGL_FRAMEBUFFER_NUMBER")
    set(uikit_backbuffer "/* UIKit needs special treatment for backbuffer behavior */\n#ifdef SDL_VIDEO_DRIVER_UIKIT")
    string(FIND "${opengl_source}" "${uikit_backbuffer}" uikit_backbuffer_index)
    if(uikit_backbuffer_index EQUAL -1)
        message(FATAL_ERROR "FNA3D UIKit backbuffer changed; update the SDL3 patch")
    endif()
    string(REPLACE "${uikit_backbuffer}" [=[/* UIKit needs special treatment for backbuffer behavior */
#if defined(USE_SDL3) && defined(SDL_PLATFORM_IOS)
    SDL_PropertiesID windowProps = SDL_GetWindowProperties(
        (SDL_Window*) presentationParameters->deviceWindowHandle
    );
    renderer->realBackbufferFBO = (GLuint) SDL_GetNumberProperty(
        windowProps, SDL_PROP_WINDOW_UIKIT_OPENGL_FRAMEBUFFER_NUMBER, 0
    );
    renderer->realBackbufferRBO = (GLuint) SDL_GetNumberProperty(
        windowProps, SDL_PROP_WINDOW_UIKIT_OPENGL_RENDERBUFFER_NUMBER, 0
    );
#elif defined(SDL_VIDEO_DRIVER_UIKIT)]=] opengl_source "${opengl_source}")
    file(WRITE "${fna3d_opengl}" "${opengl_source}")
endif()
set(fna3d_entry "${fna3d_SOURCE_DIR}/src/FNA3D.c")
file(READ "${fna3d_entry}" entry_source)
if(NOT entry_source MATCHES "RAL_MeasurePresent")
    set(swap_call "\tdevice->SwapBuffers(\n")
    string(FIND "${entry_source}" "${swap_call}" swap_call_index)
    if(swap_call_index EQUAL -1)
        message(FATAL_ERROR "FNA3D swap call changed")
    endif()
    string(REPLACE "${swap_call}" "\textern void RAL_MeasurePresent(void);\n\tRAL_MeasurePresent();\n${swap_call}" entry_source "${entry_source}")
    file(WRITE "${fna3d_entry}" "${entry_source}")
endif()
find_package(Python3 REQUIRED COMPONENTS Interpreter)
execute_process(COMMAND "${Python3_EXECUTABLE}" "${CMAKE_CURRENT_SOURCE_DIR}/patch-hdr.py" "${fna3d_SOURCE_DIR}"
    COMMAND_ERROR_IS_FATAL ANY)
add_subdirectory("${fna3d_SOURCE_DIR}" "${fna3d_BINARY_DIR}")

add_library(theorafile STATIC "${theorafile_SOURCE_DIR}/theorafile.c")
target_include_directories(theorafile PRIVATE "${theorafile_SOURCE_DIR}/lib")
file(GLOB THEORA_SOURCES CONFIGURE_DEPENDS
    "${theorafile_SOURCE_DIR}/lib/ogg/*.c"
    "${theorafile_SOURCE_DIR}/lib/theora/*.c"
    "${theorafile_SOURCE_DIR}/lib/vorbis/*.c")
target_sources(theorafile PRIVATE ${THEORA_SOURCES})
