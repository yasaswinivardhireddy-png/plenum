// The BACnet side of the controller: its objects, and the answer to every request that can reach it.
#pragma once

#include <array>
#include <cstddef>
#include <cstdint>

#include "wire.hpp"

namespace bacnet {

constexpr size_t kMaxApdu = 1476;                 // Largest message that fits into one Ethernet frame.
constexpr size_t kMaxPacket = kMaxApdu + 4 + 21;  // Plus the BACnet/IP header and the longest network header.
constexpr uint32_t kVendorId = 999;               // Reserved by ASHRAE, never given to a real vendor.

enum ObjectType : uint16_t {
    AnalogInput = 0,
    AnalogOutput = 1,
    AnalogValue = 2,
    BinaryValue = 5,
    Device = 8,
    MultiStateValue = 19
};

// Engineering units.
enum Units : uint32_t { Celsius = 62, LitersPerSecond = 87, NoUnits = 95, Percent = 98 };

// One point of the controller. Values that people may override have a priority array: 16 slots, of which the lowest
// filled one wins. With all slots empty, the value set by the control loop counts.
struct Object {
    ObjectId id;
    const char* name;
    uint32_t units;
    float value;
    float low = 0, high = 0;  // Accepted range of a write.
    bool writable = false;
    std::array<float, 16> slots{};
    uint16_t filled = 0;  // Bit n: slot n is in use.

    float present() const {
        for (size_t i = 0; i < slots.size(); ++i)
            if (filled >> i & 1) return slots[i];
        return value;
    }
};

struct Controller {
    enum Point {
        ZoneTemp, DischargeTemp, SupplyTemp, Airflow, Overruns, Damper, Reheat, CoolSetpoint, HeatSetpoint, Occupied, Fault,
        Count
    };

    uint32_t instance;
    char name[24];
    std::array<Object, Count> objects;

    explicit Controller(uint32_t deviceInstance);

    float get(Point point) const { return objects[point].present(); }
    void set(Point point, float value) { objects[point].value = value; }
};

// Handles one UDP packet. Returns the length of the reply in `reply`, or 0 when there is nothing to say.
size_t answer(Controller& controller, const uint8_t* packet, size_t size, uint8_t* reply, size_t capacity);

}  // namespace bacnet
