// Streamer Pro: el hilo de los efectos VST3. Los efectos exigen crearse, abrirse y borrarse en un mismo hilo con mensajes de
// Windows; el motor de la app no los tiene, así que ellos tienen el suyo. Nadie espera por este hilo: si un efecto se tranca,
// se tranca él solo.
// SPDX-License-Identifier: GPL-2.0-or-later
#pragma once
#include <functional>

namespace hilo_ui {
// tick corre en cada vuelta y dice en cuántos ms quiere la próxima (INFINITE = cuando haya algo que hacer).
bool start(unsigned long (*tick)());
// Cierra el hilo si ya no queda ningún efecto. Falso = queda alguno o está trancado: el hilo sigue vivo hasta que cierre la app.
bool stop();
// Deja f en cola. Corre siempre en la vuelta de afuera, nunca metida dentro de un menú o cuadro que el efecto tenga abierto.
void post(std::function<void()> f);
// Una vuelta más, sin candados ni memoria: se puede llamar desde el hilo del sonido.
void wake();
// Cuántos efectos hay vivos.
void retain();
void release();
} // namespace hilo_ui
