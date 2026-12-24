#include <gtest/gtest.h>

#include <cmath>
#include <limits>
#include <random>
#include <vector>

#include "bacnet.hpp"

using bacnet::Controller;
using bacnet::ObjectId;
using bacnet::Reader;
using bacnet::Tag;
using bacnet::Writer;
using Bytes = std::vector<uint8_t>;

namespace {

constexpr ObjectId kZoneTemp{bacnet::AnalogInput, 1}, kCoolSetpoint{bacnet::AnalogValue, 1}, kOccupancy{bacnet::BinaryValue, 1};
constexpr uint32_t kPresentValue = 85, kUnits = 117, kPriorityArray = 87, kObjectList = 76;

// Wraps an APDU into the BACnet/IP and network headers of a direct message.
Bytes packet(const Bytes& apdu, Bytes network = {0x01, 0x04}) {
    Bytes p{0x81, 0x0A, 0, 0};
    p.insert(p.end(), network.begin(), network.end());
    p.insert(p.end(), apdu.begin(), apdu.end());
    p[2] = static_cast<uint8_t>(p.size() >> 8);
    p[3] = static_cast<uint8_t>(p.size());
    return p;
}

// Sends a packet and returns the APDU of the reply, or nothing.
Bytes send(Controller& c, const Bytes& request) {
    uint8_t reply[bacnet::kMaxPacket];
    const size_t size = bacnet::answer(c, request.data(), request.size(), reply, sizeof reply);
    return size > 6 ? Bytes(reply + 6, reply + size) : Bytes{};
}

template <typename Fill>
Bytes confirmed(uint8_t service, Fill fill) {
    uint8_t data[512];
    Writer w(data, sizeof data);
    fill(w);
    Bytes apdu{0x00, 0x05, 7, service};
    apdu.insert(apdu.end(), data, data + w.size());
    return packet(apdu);
}

Bytes readProperty(ObjectId id, uint32_t property, int index = -1) {
    return confirmed(12, [&](Writer& w) {
        w.contextId(0, id);
        w.context(1, property);
        if (index >= 0) w.context(2, static_cast<uint32_t>(index));
    });
}

template <typename Value>
Bytes writeProperty(ObjectId id, uint32_t property, Value value, uint32_t priority = 8) {
    return confirmed(15, [&](Writer& w) {
        w.contextId(0, id);
        w.context(1, property);
        w.open(3);
        value(w);
        w.close(3);
        w.context(4, priority);
    });
}

Bytes writeReal(ObjectId id, float value, uint32_t priority = 8) {
    return writeProperty(id, kPresentValue, [=](Writer& w) { w.real(value); }, priority);
}

float realAt(const Bytes& b, size_t at) {
    const uint32_t raw = uint32_t{b[at]} << 24 | uint32_t{b[at + 1]} << 16 | uint32_t{b[at + 2]} << 8 | b[at + 3];
    float value;
    std::memcpy(&value, &raw, sizeof value);
    return value;
}

const Bytes kWriteAccepted{0x20, 7, 15};
Bytes error(uint8_t service, uint8_t errorClass, uint8_t code) { return {0x50, 7, service, 0x91, errorClass, 0x91, code}; }

}  // namespace

TEST(WhoIs, AnswersWithIdentity) {
    Controller c(1001);
    const Bytes reply = send(c, packet({0x10, 8}));
    // I-Am, device 1001, 1476 bytes, no segmentation, vendor 999.
    EXPECT_EQ(reply, (Bytes{0x10, 0, 0xC4, 0x02, 0x00, 0x03, 0xE9, 0x22, 0x05, 0xC4, 0x91, 3, 0x22, 0x03, 0xE7}));
}

TEST(WhoIs, RespectsTheRange) {
    Controller c(1001);
    EXPECT_FALSE(send(c, packet({0x10, 8, 0x0A, 0x03, 0xE8, 0x1A, 0x03, 0xEA})).empty());  // 1000 to 1002
    EXPECT_TRUE(send(c, packet({0x10, 8, 0x0A, 0x03, 0xEA, 0x1A, 0x03, 0xEC})).empty());   // 1002 to 1004
}

TEST(ReadPropertyTest, ReturnsThePresentValue) {
    Controller c(1001);
    c.set(Controller::ZoneTemp, 22.5f);
    const Bytes reply = send(c, readProperty(kZoneTemp, kPresentValue));
    ASSERT_EQ(reply.size(), 17u);
    EXPECT_EQ(Bytes(reply.begin(), reply.begin() + 12), (Bytes{0x30, 7, 12, 0x0C, 0, 0, 0, 1, 0x19, 85, 0x3E, 0x44}));
    EXPECT_FLOAT_EQ(realAt(reply, 12), 22.5f);
    EXPECT_EQ(reply.back(), 0x3F);
}

TEST(ReadPropertyTest, ExplainsWhatIsWrong) {
    Controller c(1001);
    EXPECT_EQ(send(c, readProperty({bacnet::AnalogInput, 99}, kPresentValue)), error(12, 1, 31));
    EXPECT_EQ(send(c, readProperty(kZoneTemp, 9999)), error(12, 2, 32));
    EXPECT_EQ(send(c, readProperty(kOccupancy, kUnits)), error(12, 2, 32));
    EXPECT_EQ(send(c, readProperty(kZoneTemp, kPresentValue, 1)), error(12, 2, 50));
    EXPECT_EQ(send(c, readProperty({bacnet::Device, 1001}, kObjectList, 99)), error(12, 2, 42));
}

TEST(ReadPropertyTest, ReadsArraysAsAWholeAndByElement) {
    Controller c(1001);
    const ObjectId device{bacnet::Device, 1001};
    const Bytes length = send(c, readProperty(device, kObjectList, 0));
    EXPECT_EQ(length[length.size() - 2], Controller::Count + 1);
    const Bytes all = send(c, readProperty(device, kObjectList));
    EXPECT_EQ(all.size(), 3u + 5 + 2 + 2 + 5 * (Controller::Count + 1));
}

TEST(ReadPropertyMultipleTest, MixesValuesAndErrors) {
    Controller c(1001);
    const Bytes reply = send(c, confirmed(14, [](Writer& w) {
        w.contextId(0, kZoneTemp);
        w.open(1);
        w.context(0, kPresentValue);
        w.context(0, 9999);
        w.close(1);
    }));
    ASSERT_GT(reply.size(), 27u);
    EXPECT_EQ(reply[0], 0x30);
    EXPECT_FLOAT_EQ(realAt(reply, 13), 23);
    // Property 9999: class "property", code "unknown property".
    EXPECT_EQ(Bytes(reply.end() - 10, reply.end()), (Bytes{0x2A, 0x27, 0x0F, 0x5E, 0x91, 2, 0x91, 32, 0x5F, 0x1F}));
}

TEST(ReadPropertyMultipleTest, ListsEveryPropertyOnRequest) {
    Controller c(1001);
    for (ObjectId id : {ObjectId{bacnet::Device, 1001}, kZoneTemp, kCoolSetpoint, kOccupancy}) {
        const Bytes reply = send(c, confirmed(14, [&](Writer& w) {
            w.contextId(0, id);
            w.open(1);
            w.context(0, 8);  // All
            w.close(1);
        }));
        ASSERT_EQ(reply[0], 0x30);
        EXPECT_GT(reply.size(), 60u);
    }
}

TEST(WritePropertyTest, LowerPriorityNumberWins) {
    Controller c(1001);
    EXPECT_EQ(send(c, writeReal(kCoolSetpoint, 26, 16)), kWriteAccepted);
    EXPECT_EQ(send(c, writeReal(kCoolSetpoint, 22, 8)), kWriteAccepted);
    EXPECT_FLOAT_EQ(c.get(Controller::CoolSetpoint), 22);
    const auto release = [](Writer& w) { w.null(); };
    EXPECT_EQ(send(c, writeProperty(kCoolSetpoint, kPresentValue, release, 8)), kWriteAccepted);
    EXPECT_FLOAT_EQ(c.get(Controller::CoolSetpoint), 26);
    EXPECT_EQ(send(c, writeProperty(kCoolSetpoint, kPresentValue, release, 16)), kWriteAccepted);
    EXPECT_FLOAT_EQ(c.get(Controller::CoolSetpoint), 24);
}

TEST(WritePropertyTest, RefusesWhatIsNotAllowed) {
    Controller c(1001);
    EXPECT_EQ(send(c, writeReal(kCoolSetpoint, 60)), error(15, 2, 37));
    EXPECT_EQ(send(c, writeReal(kCoolSetpoint, std::numeric_limits<float>::quiet_NaN())), error(15, 2, 37));
    EXPECT_EQ(send(c, writeReal(kCoolSetpoint, 22, 6)), error(15, 2, 40));
    EXPECT_EQ(send(c, writeReal(kZoneTemp, 22)), error(15, 2, 40));
    EXPECT_EQ(send(c, writeReal({bacnet::Device, 1001}, 22)), error(15, 2, 40));
    EXPECT_EQ(send(c, writeProperty(kCoolSetpoint, kPresentValue, [](Writer& w) { w.unsignedInt(22); })), error(15, 2, 9));
    EXPECT_EQ(send(c, writeReal(kCoolSetpoint, 22, 17)), (Bytes{0x60, 7, 4}));
    EXPECT_FLOAT_EQ(c.get(Controller::CoolSetpoint), 24);
}

TEST(Protocol, RefusesUnknownSegmentedAndBrokenRequests) {
    Controller c(1001);
    EXPECT_EQ(send(c, confirmed(20, [](Writer&) {})), (Bytes{0x60, 7, 9}));
    Bytes segmented = readProperty(kZoneTemp, kPresentValue);
    segmented[6] |= 0x08;
    EXPECT_EQ(send(c, segmented), (Bytes{0x71, 7, 4}));
    EXPECT_EQ(send(c, confirmed(12, [](Writer& w) { w.contextId(0, kZoneTemp); })), (Bytes{0x60, 7, 4}));
    Bytes wrongLength = readProperty(kZoneTemp, kPresentValue);
    ++wrongLength[3];
    EXPECT_TRUE(send(c, wrongLength).empty());
}

TEST(Protocol, AnswersThroughARouter) {
    Controller c(1001);
    // Source network 5, address 0x2A.
    const Bytes request = packet({0x00, 0x05, 7, 12, 0x0C, 0, 0, 0, 1, 0x19, 85}, {0x01, 0x0C, 0x00, 0x05, 0x01, 0x2A});
    uint8_t reply[bacnet::kMaxPacket];
    const size_t size = bacnet::answer(c, request.data(), request.size(), reply, sizeof reply);
    ASSERT_GT(size, 11u);
    EXPECT_EQ(Bytes(reply + 4, reply + 11), (Bytes{0x01, 0x20, 0x00, 0x05, 0x01, 0x2A, 0xFF}));
}

// The network is not trusted: whatever arrives, the controller must neither crash nor leave the allowed range.
TEST(Protocol, SurvivesRandomChangesToValidPackets) {
    std::mt19937 random(42);
    Controller c(1001);
    const Bytes seeds[] = {packet({0x10, 8}), readProperty(kZoneTemp, kPresentValue), writeReal(kCoolSetpoint, 23),
                           confirmed(14, [](Writer& w) {
                               w.contextId(0, {bacnet::Device, 1001});
                               w.open(1);
                               w.context(0, 8);
                               w.close(1);
                           })};
    uint8_t reply[bacnet::kMaxPacket];
    for (int i = 0; i < 200'000; ++i) {
        Bytes p = seeds[random() % 4];
        for (unsigned n = random() % 4 + 1; n > 0; --n) p[random() % p.size()] = static_cast<uint8_t>(random());
        if (random() % 4 == 0) p.resize(random() % p.size() + 1);
        if (p.size() > 3) p[2] = 0, p[3] = static_cast<uint8_t>(p.size());
        ASSERT_LE(bacnet::answer(c, p.data(), p.size(), reply, sizeof reply), sizeof reply);
        const float setpoint = c.get(Controller::CoolSetpoint);
        ASSERT_TRUE(setpoint >= 10 && setpoint <= 35);
    }
}
