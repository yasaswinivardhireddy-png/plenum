// Temperature control for one room, and the simulated room it acts on.
#pragma once

#include <algorithm>
#include <cstdint>

// Proportional-integral control with an output of 0 to 100 percent.
class PiLoop {
public:
    PiLoop(float gain, float integralSeconds) : gain_(gain), integralSeconds_(integralSeconds) {}

    float update(float error, float seconds) {
        const float proportional = gain_ * error;
        // Anti-windup: the integral may only fill what the proportional part leaves, so it unwinds at once.
        integral_ = std::clamp(integral_ + proportional * seconds / integralSeconds_, 0.0f, 100.0f);
        const float output = std::clamp(proportional + integral_, 0.0f, 100.0f);
        integral_ = std::min(integral_, std::max(0.0f, 100.0f - std::max(0.0f, proportional)));
        return output;
    }

private:
    float gain_;
    float integralSeconds_;
    float integral_ = 0;
};

// Cold air comes from a central unit. The damper sets how much of it enters the room, and a hot-water valve can
// reheat it on the way. The room gets the smallest airflow while nobody needs cooling, so that the air stays fresh.
struct VavControl {
    static constexpr float kMinimumDamper = 15, kHeatingDamper = 35, kSetback = 3;

    PiLoop cooling{35, 900}, heating{35, 900};
    float damper = kMinimumDamper, reheat = 0;

    void update(float temperature, float coolSetpoint, float heatSetpoint, bool occupied, float seconds) {
        const float setback = occupied ? 0 : kSetback;
        const float cool = cooling.update(temperature - (coolSetpoint + setback), seconds);
        reheat = heating.update(heatSetpoint - setback - temperature, seconds);
        damper = kMinimumDamper + cool * (100 - kMinimumDamper) / 100;
        if (reheat > 0) damper = std::max(damper, kHeatingDamper);
    }
};

enum class SimulatedFault : uint8_t { None = 1, DamperStuck, ReheatLeak, SensorStuck, SupplyAirWarm, HighLoad };

// Heat balance of a 100 square metre office. Temperatures in degrees Celsius, power in watts.
class Room {
public:
    static constexpr float kMaxAirflow = 300;             // L/s with the damper fully open.
    static constexpr float kAirHeat = 1.206f;             // W per K for each L/s of air.
    static constexpr float kReheatPower = 4000;           // W with the valve fully open.
    static constexpr float kWallLoss = 80;                // W per K between the room and the outside.
    static constexpr float kHeatCapacity = 1.5e6f;        // J per K for air, furniture and walls.
    static constexpr float kOccupiedLoad = 2000, kEmptyLoad = 300, kExtraLoad = 4000;
    static constexpr float kStuckReading = 27.5f;         // What a broken sensor reports, whatever the room does.

    float outdoor = 31;
    float temperature = 23.5f, discharge = 13, supply = 13, airflow = 45, measured = 23.5f;

    void step(float damper, float reheat, bool occupied, SimulatedFault fault, float seconds) {
        if (fault == SimulatedFault::DamperStuck) damper = 10;
        if (fault == SimulatedFault::ReheatLeak) reheat = std::max(reheat, 65.0f);
        const float supplyTarget = fault == SimulatedFault::SupplyAirWarm ? 21.0f : 13.0f;
        // Sub-steps keep the model stable when the simulation runs faster than real time.
        for (; seconds > 0; seconds -= 10) {
            const float dt = std::min(seconds, 10.0f);
            supply += (supplyTarget - supply) * dt / 300;
            airflow += (kMaxAirflow * damper / 100 - airflow) * std::min(1.0f, dt / 20);
            const float heatPerKelvin = kAirHeat * std::max(airflow, 5.0f);
            discharge = supply + std::min(kReheatPower * reheat / 100 / heatPerKelvin, 30.0f);
            const float load = (occupied ? kOccupiedLoad : kEmptyLoad) + (fault == SimulatedFault::HighLoad ? kExtraLoad : 0);
            const float power = load + kWallLoss * (outdoor - temperature) + heatPerKelvin * (discharge - temperature);
            temperature += power * dt / kHeatCapacity;
        }
        if (fault == SimulatedFault::SensorStuck) measured = kStuckReading;
        else measured = temperature + noise();
    }

private:
    // A real sensor never reads exactly the same value twice. This one varies by up to 0.05 degrees.
    float noise() {
        random_ = random_ * 1664525u + 1013904223u;
        return (static_cast<float>(random_ >> 16) / 65535.0f - 0.5f) * 0.1f;
    }

    uint32_t random_ = 1;
};
