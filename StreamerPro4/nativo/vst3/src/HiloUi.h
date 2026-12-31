// Streamer Pro: el hilo de las ventanas de los efectos VST3. En OBS todo esto corre en el hilo de Qt; aquí el motor vive en
// un hilo sin mensajes de Windows, así que los efectos (que exigen crearse, abrirse y borrarse en un mismo hilo con
// mensajes) tienen el suyo.
// SPDX-License-Identifier: GPL-2.0-or-later
#pragma once
#include <functional>

namespace hilo_ui {
bool start();
// Corre lo pendiente, cierra el hilo y lo espera.
void stop();
// Corre f en el hilo de las ventanas y espera. Si ya se está en él, la corre ahí mismo.
void run(const std::function<void()> &f);
// La deja en cola y sigue.
void post(std::function<void()> f);
} // namespace hilo_ui
