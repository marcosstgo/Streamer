# El módulo obs-vst3 de OBS 33.1.0 sin Qt, para el libobs 33.0.3 que trae Streamer Pro. Lo llama compilar.ps1.
cmake_minimum_required(VERSION 3.28)
project(obs-vst3-sp LANGUAGES C CXX)

foreach(v OBS_VST3_DIR LIBOBS_DIR OBS_LIB VST3_SDK_DIR)
  if(NOT DEFINED ${v})
    message(FATAL_ERROR "Falta -D${v}")
  endif()
endforeach()

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
add_compile_definitions(UNICODE _UNICODE NOMINMAX WIN32_LEAN_AND_MEAN RELEASE=1 _CRT_SECURE_NO_WARNINGS _SILENCE_CXX17_CODECVT_HEADER_DEPRECATION_WARNING)
add_compile_options(/utf-8 /EHsc /MP /Zi)
add_link_options(/DEBUG:FULL /OPT:REF /OPT:ICF)

set(S ${VST3_SDK_DIR})
add_library(sdk STATIC
  ${S}/pluginterfaces/base/coreiids.cpp ${S}/pluginterfaces/base/funknown.cpp
  ${S}/public.sdk/source/common/commonstringconvert.cpp ${S}/public.sdk/source/common/memorystream.cpp
  ${S}/public.sdk/source/common/threadchecker_win32.cpp
  ${S}/public.sdk/source/vst/hosting/connectionproxy.cpp ${S}/public.sdk/source/vst/hosting/eventlist.cpp
  ${S}/public.sdk/source/vst/hosting/hostclasses.cpp ${S}/public.sdk/source/vst/hosting/module.cpp
  ${S}/public.sdk/source/vst/hosting/module_win32.cpp ${S}/public.sdk/source/vst/hosting/parameterchanges.cpp
  ${S}/public.sdk/source/vst/hosting/pluginterfacesupport.cpp ${S}/public.sdk/source/vst/hosting/plugprovider.cpp
  ${S}/public.sdk/source/vst/hosting/processdata.cpp ${S}/public.sdk/source/vst/moduleinfo/moduleinfoparser.cpp
  ${S}/public.sdk/source/vst/utility/stringconvert.cpp ${S}/public.sdk/source/vst/vstinitiids.cpp)
target_include_directories(sdk PUBLIC ${S})

set(P ${OBS_VST3_DIR})
include_directories(${CMAKE_CURRENT_SOURCE_DIR}/src ${P} ${LIBOBS_DIR})

add_library(obs-vst3 MODULE
  src/HiloUi.cpp src/VST3EditorWindow.cpp
  ${P}/VST3ComponentHolder.cpp ${P}/VST3HostApp.cpp ${P}/VST3Plugin.cpp ${P}/VST3Scanner.cpp ${P}/obs-vst3.cpp ${P}/plugin-main.cpp)
target_link_libraries(obs-vst3 PRIVATE sdk ${OBS_LIB} ole32 user32 gdi32 shell32)

add_executable(obs-vst3-scanner ${P}/vst3-scan/vst3-scanner.cpp ${P}/VST3Scanner.cpp)
target_link_libraries(obs-vst3-scanner PRIVATE sdk ${OBS_LIB} ole32 user32 shell32)
target_link_options(obs-vst3-scanner PRIVATE /ENTRY:wmainCRTStartup)

add_executable(prueba-vst3 prueba/prueba.cpp)
target_link_libraries(prueba-vst3 PRIVATE ${OBS_LIB} ole32 user32 gdi32 psapi)
