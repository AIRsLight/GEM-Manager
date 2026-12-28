# GEMCore

The C++17 library used by GEM Manager to compare and merge GEM scripts.
The desktop app provides the file index and reads the contents of local files or archive members.
The API in [gem_core.h](gem_core.h) processes data through synchronous host callbacks.

GEMCore is embedded in the desktop executable and loaded only by the manager.
It is not a game plugin. Do not install the DLL in the game directory.

Run the build from the [repository root](../README.md) to compile the library and run its CTest tests.
