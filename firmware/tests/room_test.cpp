#include <gtest/gtest.h>

#include "room.hpp"

namespace {

struct Simulation {
    VavControl control;
    Room room;
    float cool = 24, heat = 21;
    bool occupied = true;

    void hours(float count, SimulatedFault fault = SimulatedFault::None) {
        for (float t = 0; t < count * 3600; t += 6) {
            control.update(room.measured, cool, heat, occupied, 6);
            room.step(control.damper, control.reheat, occupied, fault, 6);
        }
    }
};

}  // namespace

TEST(PiLoopTest, StaysInRangeAndUnwindsAtOnce) {
    PiLoop loop(35, 900);
    for (int i = 0; i < 1000; ++i) EXPECT_LE(loop.update(10, 60), 100);
    EXPECT_LT(loop.update(-0.5f, 60), 100);  // Hours of full output must not delay the way back.
}

TEST(RoomTest, HoldsTheCoolingSetpointOnAHotDay) {
    Simulation run;
    run.hours(8);
    EXPECT_NEAR(run.room.temperature, 24, 0.5);
    EXPECT_GT(run.control.damper, 30);
    EXPECT_EQ(run.control.reheat, 0);
}

TEST(RoomTest, HoldsTheHeatingSetpointOnAColdDay) {
    Simulation run;
    run.room.outdoor = -5;
    run.hours(8);
    EXPECT_NEAR(run.room.temperature, 21, 0.6);
    EXPECT_GT(run.control.reheat, 0);
}

TEST(RoomTest, SavesEnergyWhenEmpty) {
    Simulation busy, empty;
    empty.occupied = false;
    busy.hours(8);
    empty.hours(8);
    EXPECT_LT(empty.room.airflow, busy.room.airflow);
    EXPECT_GT(empty.room.temperature, busy.room.temperature + 1);
}

// Every simulated fault makes the room too warm, but each leaves a different trace in the other readings.
TEST(RoomTest, StuckDamperShowsAsLowAirflowAtFullCommand) {
    Simulation run;
    run.hours(6, SimulatedFault::DamperStuck);
    EXPECT_GT(run.room.temperature, 26);
    EXPECT_GT(run.control.damper, 95);
    EXPECT_LT(run.room.airflow, 40);
}

TEST(RoomTest, LeakingValveShowsAsWarmAirWithoutReheatCommand) {
    Simulation run;
    run.hours(6, SimulatedFault::ReheatLeak);
    EXPECT_GT(run.room.temperature, 25.5);
    EXPECT_EQ(run.control.reheat, 0);
    EXPECT_GT(run.room.discharge - run.room.supply, 5);
}

TEST(RoomTest, StuckSensorShowsAsAReadingThatNeverChanges) {
    Simulation run;
    run.hours(1);
    run.hours(1, SimulatedFault::SensorStuck);
    const float reading = run.room.measured;
    run.hours(4, SimulatedFault::SensorStuck);
    EXPECT_EQ(run.room.measured, reading);
    EXPECT_LT(run.room.temperature, run.heat);  // The real room is too cold by now.
}

TEST(RoomTest, WarmSupplyAirAndHighLoadDiffer) {
    Simulation warmAir, highLoad;
    warmAir.hours(6, SimulatedFault::SupplyAirWarm);
    highLoad.hours(6, SimulatedFault::HighLoad);
    EXPECT_GT(warmAir.room.temperature, 25.5);
    EXPECT_GT(warmAir.room.supply, 20);
    EXPECT_GT(highLoad.room.temperature, 25.5);
    EXPECT_LT(highLoad.room.supply, 14);
    EXPECT_GT(highLoad.room.airflow, 290);
}
