#include <SDL.h>
#include <SDL_image.h>
#include <cstdlib>
#include <cstdint>
#include <string>

#ifdef _WIN32
#include <windows.h>
#include <objbase.h>
#define YEGUO_EXPORT extern "C" __declspec(dllexport)
#define YEGUO_CALL __cdecl
#else
#define YEGUO_EXPORT extern "C" __attribute__((visibility("default")))
#define YEGUO_CALL
#endif

#include "she/sdl2/sdl2_display.h"

extern int app_main(int argc, char* argv[]);

// Runs the original LibreSprite application loop in the calling thread.
// The YeGuo host calls this on a dedicated worker thread. The native display
// attaches to the supplied Avalonia child host while still hidden, before the
// first visible frame. No editor algorithm is reimplemented in managed code.
YEGUO_EXPORT int YEGUO_CALL yeguo_run_editor(const char* projectPath,
                                             const char* sessionDirectory,
                                             const char* resourceExecutable,
                                             std::intptr_t parentWindow)
{
  if (!projectPath || !*projectPath || !sessionDirectory || !*sessionDirectory ||
      !resourceExecutable || !*resourceExecutable)
    return -10;

#ifdef _WIN32
  const char* oldSessionValue = std::getenv("YEGUO_SESSION_DIR");
  const bool hadSession = oldSessionValue && *oldSessionValue;
  const std::string oldSession = hadSession ? oldSessionValue : "";
  const char* oldAppPathValue = std::getenv("YEGUO_APP_PATH");
  const bool hadAppPath = oldAppPathValue && *oldAppPathValue;
  const std::string oldAppPath = hadAppPath ? oldAppPathValue : "";
  const char* oldParentValue = std::getenv("YEGUO_EMBED_PARENT_HWND");
  const bool hadParent = oldParentValue && *oldParentValue;
  const std::string oldParent = hadParent ? oldParentValue : "";
  const char* oldDpiValue = std::getenv("SDL_WINDOWS_DPI_AWARENESS");
  const bool hadDpi = oldDpiValue && *oldDpiValue;
  const std::string oldDpi = hadDpi ? oldDpiValue : "";
  if (_putenv_s("YEGUO_SESSION_DIR", sessionDirectory) != 0)
    return -11;
  if (_putenv_s("YEGUO_APP_PATH", resourceExecutable) != 0)
    return -12;
  const std::string parentAsText = std::to_string(static_cast<std::uintptr_t>(parentWindow));
  if (_putenv_s("YEGUO_EMBED_PARENT_HWND", parentAsText.c_str()) != 0)
    return -14;
  if (_putenv_s("SDL_WINDOWS_DPI_AWARENESS", "permonitorv2") != 0)
    return -13;
#else
  if (setenv("YEGUO_SESSION_DIR", sessionDirectory, 1) != 0)
    return -11;
  if (setenv("YEGUO_APP_PATH", resourceExecutable, 1) != 0)
    return -12;
#endif


  // Mirror the SDL bootstrap performed by she/sdl2/she.cpp::main().
  // The in-process entry bypasses that executable entry point, so SDL and
  // SDL_image must be initialized explicitly before app_main creates UI.
  SDL_SetHint(SDL_HINT_VIDEO_ALLOW_SCREENSAVER, "1");
  SDL_SetHint(SDL_HINT_WINDOWS_DPI_AWARENESS, "permonitorv2");
  if (SDL_Init(SDL_INIT_VIDEO | SDL_INIT_EVENTS) != 0)
    return -20;
  if (!IMG_Init(-1)) {
    SDL_Quit();
    return -21;
  }
  SDL_EventState(SDL_FINGERMOTION, SDL_ENABLE);

  std::string executable = resourceExecutable;
  char* argv[] = {
    const_cast<char*>(executable.c_str()),
    const_cast<char*>(projectPath),
    nullptr
  };
  const int result = app_main(2, argv);

  // app_main owns the complete she::System/SDL lifecycle. Do not quit SDL a second time.
#ifdef _WIN32
  _putenv_s("YEGUO_SESSION_DIR", hadSession ? oldSession.c_str() : "");
  _putenv_s("YEGUO_APP_PATH", hadAppPath ? oldAppPath.c_str() : "");
  _putenv_s("YEGUO_EMBED_PARENT_HWND", hadParent ? oldParent.c_str() : "");
  _putenv_s("SDL_WINDOWS_DPI_AWARENESS", hadDpi ? oldDpi.c_str() : "");
  CoUninitialize();
#endif
  return result;
}

YEGUO_EXPORT std::intptr_t YEGUO_CALL yeguo_get_window_handle()
{
  // Read the HWND cached by SDL2Display on the window-owning thread. Calling
  // SDL_GetWindowWMInfo from the Avalonia thread races SDL initialization.
  return she::nativeWindowHandle();
}

// Called from the Avalonia UI thread to request a graceful exit from the SDL event loop.
YEGUO_EXPORT int YEGUO_CALL yeguo_request_close()
{
  SDL_Event event{};
  event.type = SDL_QUIT;
  return SDL_PushEvent(&event);
}