# Los efectos VST3 de Streamer Pro sobre el anfitrión de OBS 33.1.0, para el libobs 33.0.3 que trae Streamer Pro. Lo llama compilar.ps1.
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

add_library(sp-vst3 MODULE
  src/filtro.cpp src/HiloUi.cpp src/VST3EditorWindow.cpp
  ${P}/VST3ComponentHolder.cpp ${P}/VST3HostApp.cpp ${P}/VST3Plugin.cpp)
target_link_libraries(sp-vst3 PRIVATE sdk ${OBS_LIB} ole32 user32 gdi32 shell32)

add_executable(sp-vst3-lista lista/lista.cpp)
target_link_libraries(sp-vst3-lista PRIVATE sdk ole32 user32 shell32)
target_link_options(sp-vst3-lista PRIVATE /ENTRY:wmainCRTStartup /SUBSYSTEM:CONSOLE)

add_executable(prueba-vst3 prueba/prueba.cpp)
target_link_libraries(prueba-vst3 PRIVATE ${OBS_LIB} ole32 user32 gdi32 psapi)

add_library(malo MODULE prueba/malo/malo.cpp
  ${S}/public.sdk/source/main/dllmain.cpp ${S}/public.sdk/source/main/pluginfactory.cpp ${S}/public.sdk/source/main/moduleinit.cpp
  ${S}/public.sdk/source/vst/vstsinglecomponenteffect.cpp ${S}/public.sdk/source/vst/vsteditcontroller.cpp
  ${S}/public.sdk/source/vst/vstbus.cpp ${S}/public.sdk/source/vst/vstparameters.cpp ${S}/public.sdk/source/vst/vstinitiids.cpp
  ${S}/public.sdk/source/common/commoniids.cpp ${S}/public.sdk/source/common/pluginview.cpp
  ${S}/base/source/baseiids.cpp ${S}/base/source/fbuffer.cpp ${S}/base/source/fdebug.cpp ${S}/base/source/fobject.cpp
  ${S}/base/source/fstreamer.cpp ${S}/base/source/fstring.cpp ${S}/base/source/updatehandler.cpp ${S}/base/thread/source/flock.cpp
  ${S}/pluginterfaces/base/conststringtable.cpp ${S}/pluginterfaces/base/coreiids.cpp ${S}/pluginterfaces/base/funknown.cpp
  ${S}/pluginterfaces/base/ustring.cpp)
target_include_directories(malo PRIVATE ${S})
target_link_libraries(malo PRIVATE ole32 user32)
add_library(revienta MODULE prueba/malo/revienta.cpp)
set_target_properties(malo revienta PROPERTIES SUFFIX .vst3)
