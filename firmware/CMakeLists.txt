cmake_minimum_required(VERSION 3.24)
project(plenum_controller VERSION 1.0.0 LANGUAGES C CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
if(NOT CMAKE_BUILD_TYPE)
  set(CMAKE_BUILD_TYPE Release)
endif()

option(PLENUM_FUZZ "Build the fuzz target (needs Clang)" OFF)
option(PLENUM_SANITIZE "Build with address and undefined behaviour checks" OFF)
if(PLENUM_SANITIZE OR PLENUM_FUZZ)
  add_compile_options(-fsanitize=address,undefined -fno-sanitize-recover=all -g)
  add_link_options(-fsanitize=address,undefined)
endif()

# Everything that does not need the kernel, so that it can be tested and fuzzed on its own.
add_library(controller STATIC src/bacnet.cpp)
target_include_directories(controller PUBLIC src)
target_compile_definitions(controller PUBLIC PLENUM_FIRMWARE_VERSION="${PROJECT_VERSION}")
if(MSVC)
  target_compile_options(controller PRIVATE /W4 /WX)
else()
  target_compile_options(controller PRIVATE -Wall -Wextra -Wconversion -Wshadow -Werror)
endif()

include(FetchContent)

if(PLENUM_FUZZ)
  target_compile_options(controller PRIVATE -fsanitize=fuzzer-no-link)
  add_executable(fuzz-bacnet tests/fuzz_bacnet.cpp)
  target_link_libraries(fuzz-bacnet PRIVATE controller)
  target_link_options(fuzz-bacnet PRIVATE -fsanitize=fuzzer)
  return()
endif()

add_library(freertos_config INTERFACE)
target_include_directories(freertos_config SYSTEM INTERFACE src)
if(WIN32)
  set(FREERTOS_PORT MSVC_MINGW CACHE STRING "" FORCE)
else()
  set(FREERTOS_PORT GCC_POSIX CACHE STRING "" FORCE)
endif()
FetchContent_Declare(freertos_kernel
  GIT_REPOSITORY https://github.com/FreeRTOS/FreeRTOS-Kernel.git
  GIT_TAG 89592801dd8b73329a7583719b7e3567b50910e5) # V11.3.3
FetchContent_MakeAvailable(freertos_kernel)

add_executable(plenum-controller src/main.cpp)
target_link_libraries(plenum-controller PRIVATE controller freertos_kernel $<$<PLATFORM_ID:Windows>:ws2_32>)

if(PROJECT_IS_TOP_LEVEL AND NOT PLENUM_NO_TESTS)
  enable_testing()
  FetchContent_Declare(googletest
    GIT_REPOSITORY https://github.com/google/googletest.git
    GIT_TAG v1.17.0)
  set(gtest_force_shared_crt ON CACHE BOOL "" FORCE)
  FetchContent_MakeAvailable(googletest)
  add_executable(controller-tests tests/bacnet_test.cpp tests/room_test.cpp)
  target_link_libraries(controller-tests PRIVATE controller GTest::gtest_main)
  include(GoogleTest)
  gtest_discover_tests(controller-tests)
endif()
