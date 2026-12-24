// Feeds arbitrary packets to the BACnet parser. One controller keeps its state, so that sequences are covered too.
#include <cstdlib>

#include "bacnet.hpp"

extern "C" int LLVMFuzzerTestOneInput(const uint8_t* data, size_t size) {
    static bacnet::Controller controller(1001);
    static uint8_t reply[bacnet::kMaxPacket];
    if (bacnet::answer(controller, data, size, reply, sizeof reply) > sizeof reply) std::abort();
    const float setpoint = controller.get(bacnet::Controller::CoolSetpoint);
    if (!(setpoint >= 10 && setpoint <= 35)) std::abort();
    return 0;
}
