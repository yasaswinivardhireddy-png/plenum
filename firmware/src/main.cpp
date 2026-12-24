// Room controller: three FreeRTOS tasks around one table of BACnet objects.
//
//   control   highest priority, every 100 ms: read the sensors, run the control loop, move damper and valve
//   bacnet    lower priority: answer requests from the network
//   watchdog  a timer that ends the program when the control task stops, as a hardware watchdog would reset a chip

#include <atomic>
#include <cstdio>
#include <cstdlib>

#include "FreeRTOS.h"
#include "bacnet.hpp"
#include "room.hpp"
#include "semphr.h"
#include "task.h"
#include "timers.h"
#include "udp.hpp"

namespace {

using bacnet::Controller;

constexpr TickType_t kControlPeriod = pdMS_TO_TICKS(100);
constexpr TickType_t kLate = pdMS_TO_TICKS(20);

float setting(const char* name, float fallback) {
    const char* text = std::getenv(name);
    return text && *text ? static_cast<float>(std::atof(text)) : fallback;
}

Controller controller(static_cast<uint32_t>(setting("PLENUM_DEVICE_ID", 1001)));
const float simulatedSpeed = setting("PLENUM_SPEED", 1);  // Simulated seconds per real second.
SemaphoreHandle_t mutex;                                  // Guards `controller`. Lends its owner the higher priority.
std::atomic<uint32_t> controlCycles{0};
UdpSocket network;

void controlTask(void*) {
    VavControl control;
    Room room;
    room.outdoor = setting("PLENUM_OUTDOOR", 31);
    const float seconds = simulatedSpeed * kControlPeriod / configTICK_RATE_HZ;
    float overruns = 0;
    TickType_t wake = xTaskGetTickCount();
    for (;;) {
        xTaskDelayUntil(&wake, kControlPeriod);
        if (xTaskGetTickCount() - wake > kLate) ++overruns;

        xSemaphoreTake(mutex, portMAX_DELAY);
        const bool occupied = controller.get(Controller::Occupied) != 0;
        control.update(room.measured, controller.get(Controller::CoolSetpoint), controller.get(Controller::HeatSetpoint), occupied,
                       seconds);
        controller.set(Controller::Damper, control.damper);
        controller.set(Controller::Reheat, control.reheat);
        // What the actuators receive can differ from the control output: people may override a command.
        room.step(controller.get(Controller::Damper), controller.get(Controller::Reheat), occupied,
                  static_cast<SimulatedFault>(static_cast<int>(controller.get(Controller::Fault))), seconds);
        controller.set(Controller::ZoneTemp, room.measured);
        controller.set(Controller::DischargeTemp, room.discharge);
        controller.set(Controller::SupplyTemp, room.supply);
        controller.set(Controller::Airflow, room.airflow);
        controller.set(Controller::Overruns, overruns);
        xSemaphoreGive(mutex);
        ++controlCycles;
    }
}

void bacnetTask(void*) {
    static uint8_t request[bacnet::kMaxPacket], reply[bacnet::kMaxPacket];
    for (;;) {
        UdpSocket::Address sender;
        const size_t size = network.receive(request, sizeof request, sender);
        if (size == 0) {
            vTaskDelay(pdMS_TO_TICKS(2));
            continue;
        }
        xSemaphoreTake(mutex, portMAX_DELAY);
        const size_t length = bacnet::answer(controller, request, size, reply, sizeof reply);
        xSemaphoreGive(mutex);
        if (length > 0) network.send(reply, length, sender);
    }
}

void watchdog(TimerHandle_t) {
    static uint32_t seen = 0;
    if (controlCycles == seen) {
        std::fprintf(stderr, "Watchdog: the control task has stopped\n");
        std::_Exit(3);
    }
    seen = controlCycles;
}

}  // namespace

int main() {
    const uint16_t port = static_cast<uint16_t>(setting("PLENUM_PORT", 47808));
    if (!network.open(port)) {
        std::fprintf(stderr, "Cannot listen on UDP port %u\n", port);
        return 1;
    }
    std::printf("%s listens on UDP port %u, simulating %.0f seconds per second\n", controller.name, port, simulatedSpeed);
    std::fflush(stdout);

    static StaticSemaphore_t mutexMemory;
    mutex = xSemaphoreCreateMutexStatic(&mutexMemory);
    static StackType_t controlStack[configMINIMAL_STACK_SIZE], bacnetStack[configMINIMAL_STACK_SIZE];
    static StaticTask_t controlMemory, bacnetMemory;
    xTaskCreateStatic(controlTask, "control", configMINIMAL_STACK_SIZE, nullptr, 3, controlStack, &controlMemory);
    xTaskCreateStatic(bacnetTask, "bacnet", configMINIMAL_STACK_SIZE, nullptr, 2, bacnetStack, &bacnetMemory);
    static StaticTimer_t timerMemory;
    xTimerStart(xTimerCreateStatic("watchdog", pdMS_TO_TICKS(2000), pdTRUE, nullptr, watchdog, &timerMemory), 0);
    vTaskStartScheduler();
    return 2;
}
