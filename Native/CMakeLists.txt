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
add_subdirectory("${fna3d_SOURCE_DIR}" "${fna3d_BINARY_DIR}")

add_library(theorafile STATIC "${theorafile_SOURCE_DIR}/theorafile.c")
target_include_directories(theorafile PRIVATE "${theorafile_SOURCE_DIR}/lib")
file(GLOB THEORA_SOURCES CONFIGURE_DEPENDS
    "${theorafile_SOURCE_DIR}/lib/ogg/*.c"
    "${theorafile_SOURCE_DIR}/lib/theora/*.c"
    "${theorafile_SOURCE_DIR}/lib/vorbis/*.c")
target_sources(theorafile PRIVATE ${THEORA_SOURCES})
