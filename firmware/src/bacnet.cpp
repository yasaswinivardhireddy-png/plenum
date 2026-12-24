#include "bacnet.hpp"

#include <cmath>
#include <cstdio>

namespace bacnet {
namespace {

using Kind = Tag::Kind;

enum Property : uint32_t {
    All = 8,
    ApduTimeout = 11,
    ApplicationSoftwareVersion = 12,
    DeviceAddressBinding = 30,
    EventState = 36,
    FirmwareRevision = 44,
    MaxApduLengthAccepted = 62,
    ModelName = 70,
    NumberOfApduRetries = 73,
    NumberOfStates = 74,
    ObjectIdentifier = 75,
    ObjectList = 76,
    ObjectName = 77,
    ObjectTypeProperty = 79,
    Optional = 80,
    OutOfService = 81,
    PresentValue = 85,
    PriorityArray = 87,
    ObjectTypesSupported = 96,
    ServicesSupported = 97,
    ProtocolVersion = 98,
    RelinquishDefault = 104,
    Required = 105,
    SegmentationSupported = 107,
    StatusFlags = 111,
    SystemStatus = 112,
    UnitsProperty = 117,
    VendorIdentifier = 120,
    VendorName = 121,
    ProtocolRevision = 139,
    DatabaseRevision = 155,
};

enum Service : uint8_t { IAm = 0, WhoIs = 8, ReadProperty = 12, ReadPropertyMultiple = 14, WriteProperty = 15 };
enum Pdu : uint8_t {
    ConfirmedRequest = 0x00,
    UnconfirmedRequest = 0x10,
    SimpleAck = 0x20,
    ComplexAck = 0x30,
    ErrorPdu = 0x50,
    RejectPdu = 0x60,
    AbortPdu = 0x71
};
constexpr uint8_t kRejectInvalidTag = 4, kRejectUnrecognizedService = 9, kAbortSegmentationNotSupported = 4;

struct Error {
    uint8_t errorClass = 0;
    uint8_t code = 0;
    explicit operator bool() const { return errorClass != 0; }
};
constexpr Error kNone{};
constexpr Error kUnknownObject{1, 31}, kInvalidDataType{2, 9}, kUnknownProperty{2, 32}, kValueOutOfRange{2, 37},
    kWriteAccessDenied{2, 40}, kInvalidArrayIndex{2, 42}, kNotAnArray{2, 50};

constexpr uint32_t kNoIndex = 0xFFFFFFFF;
constexpr uint32_t kAnyDevice = 0x3FFFFF;  // A client that does not know the instance yet may ask for this one.

constexpr uint32_t kDeviceProperties[] = {
    ObjectIdentifier,      ObjectName,      ObjectTypeProperty,         SystemStatus,          VendorName,
    VendorIdentifier,      ModelName,       FirmwareRevision,           ApplicationSoftwareVersion,
    ProtocolVersion,       ProtocolRevision, ServicesSupported,         ObjectTypesSupported,  ObjectList,
    MaxApduLengthAccepted, SegmentationSupported, ApduTimeout,          NumberOfApduRetries,   DeviceAddressBinding,
    DatabaseRevision};
constexpr uint32_t kPointProperties[] = {ObjectIdentifier, ObjectName,    ObjectTypeProperty, PresentValue,
                                         StatusFlags,      EventState,    OutOfService,       UnitsProperty,
                                         NumberOfStates,   PriorityArray, RelinquishDefault};

void writeValue(const Object& object, float value, Writer& out) {
    switch (object.id.type) {
        case BinaryValue: return out.enumerated(value != 0);
        case MultiStateValue: return out.unsignedInt(static_cast<uint32_t>(value));
        default: return out.real(value);
    }
}

// Writes a whole array, its length (index 0) or one element (index 1 and up), as clause 12.1.5 asks.
template <typename WriteElement>
Error writeArray(uint32_t index, uint32_t count, Writer& out, WriteElement writeElement) {
    if (index == kNoIndex) {
        for (uint32_t i = 0; i < count; ++i) writeElement(i);
        return kNone;
    }
    if (index > count) return kInvalidArrayIndex;
    if (index == 0) out.unsignedInt(count);
    else writeElement(index - 1);
    return kNone;
}

Error readDevice(const Controller& c, uint32_t property, uint32_t index, Writer& out) {
    if (property == ObjectList)
        return writeArray(index, Controller::Count + 1, out, [&](uint32_t i) {
            out.id(i == 0 ? ObjectId{Device, c.instance} : c.objects[i - 1].id);
        });
    switch (property) {
        case ObjectIdentifier: out.id({Device, c.instance}); break;
        case ObjectName: out.text(c.name); break;
        case ObjectTypeProperty: out.enumerated(Device); break;
        case SystemStatus: out.enumerated(0); break;  // Operational.
        case VendorName: out.text("Plenum (simulated)"); break;
        case VendorIdentifier: out.unsignedInt(kVendorId); break;
        case ModelName: out.text("PL-VAV1"); break;
        case FirmwareRevision:
        case ApplicationSoftwareVersion: out.text(PLENUM_FIRMWARE_VERSION); break;
        case ProtocolVersion: out.unsignedInt(1); break;
        case ProtocolRevision: out.unsignedInt(14); break;
        case ServicesSupported: out.bits(40, {ReadProperty, ReadPropertyMultiple, WriteProperty, 26, 34}); break;
        case ObjectTypesSupported:
            out.bits(56, {AnalogInput, AnalogOutput, AnalogValue, BinaryValue, Device, MultiStateValue});
            break;
        case MaxApduLengthAccepted: out.unsignedInt(kMaxApdu); break;
        case SegmentationSupported: out.enumerated(3); break;  // None.
        case ApduTimeout: out.unsignedInt(3000); break;
        case NumberOfApduRetries: out.unsignedInt(3); break;
        case DeviceAddressBinding: break;  // An empty list.
        case DatabaseRevision: out.unsignedInt(1); break;
        default: return kUnknownProperty;
    }
    return index == kNoIndex ? kNone : kNotAnArray;
}

Error readPoint(const Object& o, uint32_t property, uint32_t index, Writer& out) {
    const bool analog = o.id.type <= AnalogValue;
    if ((property == UnitsProperty && !analog) || (property == NumberOfStates && o.id.type != MultiStateValue) ||
        ((property == PriorityArray || property == RelinquishDefault) && !o.writable))
        return kUnknownProperty;
    if (property == PriorityArray)
        return writeArray(index, 16, out, [&](uint32_t i) {
            if (o.filled >> i & 1) writeValue(o, o.slots[i], out);
            else out.null();
        });
    switch (property) {
        case ObjectIdentifier: out.id(o.id); break;
        case ObjectName: out.text(o.name); break;
        case ObjectTypeProperty: out.enumerated(o.id.type); break;
        case PresentValue: writeValue(o, o.present(), out); break;
        case StatusFlags:  // Four flags. The third one says that a person has overridden the value.
            if (o.filled) out.bits(4, {2});
            else out.bits(4, {255});
            break;
        case EventState: out.enumerated(0); break;
        case OutOfService: out.boolean(false); break;
        case UnitsProperty: out.enumerated(o.units); break;
        case NumberOfStates: out.unsignedInt(static_cast<uint32_t>(o.high)); break;
        case RelinquishDefault: writeValue(o, o.value, out); break;
        default: return kUnknownProperty;
    }
    return index == kNoIndex ? kNone : kNotAnArray;
}

bool isDevice(const Controller& c, ObjectId id) {
    return id.type == Device && (id.instance == c.instance || id.instance == kAnyDevice);
}

const Object* find(const Controller& c, ObjectId id) {
    for (const Object& object : c.objects)
        if (object.id == id) return &object;
    return nullptr;
}

Error read(const Controller& c, ObjectId id, uint32_t property, uint32_t index, Writer& out) {
    if (isDevice(c, id)) return readDevice(c, property, index, out);
    const Object* object = find(c, id);
    return object ? readPoint(*object, property, index, out) : kUnknownObject;
}

Error readProperty(const Controller& c, Reader& in, Writer& out) {
    const ObjectId id = in.contextId(0);
    const uint32_t property = in.context(1);
    const uint32_t index = in.next(Kind::Context, 2) ? in.context(2) : kNoIndex;
    if (!in.ok()) return kNone;
    out.contextId(0, isDevice(c, id) ? ObjectId{Device, c.instance} : id);
    out.context(1, property);
    if (index != kNoIndex) out.context(2, index);
    out.open(3);
    const Error error = read(c, id, property, index, out);
    out.close(3);
    return error;
}

// One property inside a multiple-read reply: either its value or the reason why there is none.
void readOne(const Controller& c, ObjectId id, uint32_t property, uint32_t index, Writer& out) {
    out.context(2, property);
    if (index != kNoIndex) out.context(3, index);
    const Writer before = out;
    out.open(4);
    const Error error = read(c, id, property, index, out);
    if (!error) return out.close(4);
    out = before;
    out.open(5);
    out.enumerated(error.errorClass);
    out.enumerated(error.code);
    out.close(5);
}

template <size_t N>
void readAll(const Controller& c, ObjectId id, const uint32_t (&properties)[N], Writer& out) {
    for (uint32_t property : properties) {
        uint8_t scratch[128];
        Writer probe(scratch, sizeof scratch);
        if (!read(c, id, property, kNoIndex, probe)) readOne(c, id, property, kNoIndex, out);
    }
}

void readPropertyMultiple(const Controller& c, Reader& in, Writer& out) {
    while (in.ok() && in.left() > 0 && out.ok()) {
        const ObjectId id = in.contextId(0);
        in.expect(Kind::Opening, 1);
        out.contextId(0, isDevice(c, id) ? ObjectId{Device, c.instance} : id);
        out.open(1);
        while (in.ok() && out.ok() && !in.next(Kind::Closing, 1)) {
            const uint32_t property = in.context(0);
            const uint32_t index = in.next(Kind::Context, 1) ? in.context(1) : kNoIndex;
            if (!in.ok()) return;
            const bool everything = property == All || property == Required || property == Optional;
            if (everything && isDevice(c, id)) readAll(c, id, kDeviceProperties, out);
            else if (everything && find(c, id)) readAll(c, id, kPointProperties, out);
            else readOne(c, id, property, index, out);
        }
        in.expect(Kind::Closing, 1);
        out.close(1);
    }
}

Error writeProperty(Controller& c, Reader& in) {
    const ObjectId id = in.contextId(0);
    const uint32_t property = in.context(1);
    const bool indexed = in.next(Kind::Context, 2);
    if (indexed) in.context(2);

    in.expect(Kind::Opening, 3);
    const Tag tag = in.tag();
    if (tag.kind != Kind::Application) in.fail();
    uint32_t raw = 0;
    if (tag.number != Boolean) {  // A boolean has no content bytes.
        if (tag.length <= 4) raw = in.number(tag.length);
        else in.skip(tag.length);
    }
    in.expect(Kind::Closing, 3);

    const uint32_t priority = in.next(Kind::Context, 4) ? in.context(4) : 16;
    if (in.left() > 0 || priority < 1 || priority > 16) in.fail();
    if (!in.ok()) return kNone;

    if (isDevice(c, id)) return kWriteAccessDenied;
    Object* object = const_cast<Object*>(find(c, id));
    if (!object) return kUnknownObject;
    if (property != PresentValue || !object->writable) {
        uint8_t scratch[128];
        Writer probe(scratch, sizeof scratch);
        return readPoint(*object, property, kNoIndex, probe) ? kUnknownProperty : kWriteAccessDenied;
    }
    if (indexed) return kNotAnArray;
    if (priority == 6) return kWriteAccessDenied;  // Reserved for minimum on/off times.

    const uint16_t slot = static_cast<uint16_t>(1u << (priority - 1));
    if (tag.number == Null) {  // Gives the point back to the next lower priority.
        object->filled = static_cast<uint16_t>(object->filled & ~slot);
        return kNone;
    }
    float value = static_cast<float>(raw);
    const uint8_t expected = object->id.type == BinaryValue ? Enumerated : object->id.type == MultiStateValue ? Unsigned : Real;
    if (tag.number != expected || (expected == Real && tag.length != 4)) return kInvalidDataType;
    if (expected == Real) std::memcpy(&value, &raw, sizeof value);
    if (!std::isfinite(value) || value < object->low || value > object->high) return kValueOutOfRange;
    object->slots[priority - 1] = value;
    object->filled = static_cast<uint16_t>(object->filled | slot);
    return kNone;
}

void handleConfirmed(Controller& c, bool segmented, Reader& in, Writer& out) {
    in.number(1);  // The largest reply the client takes. Every BACnet/IP client takes our 1476 bytes.
    const uint32_t invokeId = in.number(1);
    const uint32_t service = in.number(1);
    if (!in.ok()) return;

    const Writer start = out;
    const auto begin = [&](Pdu type, uint32_t detail) {  // Starts the reply, dropping anything written before.
        out = start;
        out.number(type, 1);
        out.number(invokeId, 1);
        out.number(detail, 1);
    };
    if (segmented) return begin(AbortPdu, kAbortSegmentationNotSupported);

    Error error;
    switch (service) {
        case ReadProperty:
            begin(ComplexAck, service);
            error = readProperty(c, in, out);
            break;
        case ReadPropertyMultiple:
            begin(ComplexAck, service);
            readPropertyMultiple(c, in, out);
            break;
        case WriteProperty:
            begin(SimpleAck, service);
            error = writeProperty(c, in);
            break;
        default: return begin(RejectPdu, kRejectUnrecognizedService);
    }
    if (!in.ok()) return begin(RejectPdu, kRejectInvalidTag);
    if (!out.ok()) return begin(AbortPdu, kAbortSegmentationNotSupported);
    if (error) {
        begin(ErrorPdu, service);
        out.enumerated(error.errorClass);
        out.enumerated(error.code);
    }
}

void handleWhoIs(const Controller& c, Reader& in, Writer& out) {
    if (in.left() > 0) {
        const uint32_t low = in.context(0), high = in.context(1);
        if (!in.ok() || c.instance < low || c.instance > high) return;
    }
    out.number(UnconfirmedRequest, 1);
    out.number(IAm, 1);
    out.id({Device, c.instance});
    out.unsignedInt(kMaxApdu);
    out.enumerated(3);  // No segmentation.
    out.unsignedInt(kVendorId);
}

}  // namespace

Controller::Controller(uint32_t deviceInstance)
    : instance(deviceInstance),
      objects{{
          {{AnalogInput, 1}, "zone-temperature", Celsius, 23},
          {{AnalogInput, 2}, "discharge-air-temperature", Celsius, 13},
          {{AnalogInput, 3}, "supply-air-temperature", Celsius, 13},
          {{AnalogInput, 4}, "airflow", LitersPerSecond, 0},
          {{AnalogInput, 5}, "control-overruns", NoUnits, 0},
          {{AnalogOutput, 1}, "damper-command", Percent, 15, 0, 100, true},
          {{AnalogOutput, 2}, "reheat-command", Percent, 0, 0, 100, true},
          {{AnalogValue, 1}, "cooling-setpoint", Celsius, 24, 10, 35, true},
          {{AnalogValue, 2}, "heating-setpoint", Celsius, 21, 10, 35, true},
          {{BinaryValue, 1}, "occupancy", NoUnits, 1, 0, 1, true},
          {{MultiStateValue, 1}, "simulated-fault", NoUnits, 1, 1, 6, true},
      }} {
    std::snprintf(name, sizeof name, "VAV-%u", static_cast<unsigned>(deviceInstance));
}

size_t answer(Controller& controller, const uint8_t* packet, size_t size, uint8_t* reply, size_t capacity) {
    Reader in(packet, size);
    const uint32_t protocol = in.number(1), function = in.number(1), length = in.number(2);
    if (protocol != 0x81 || length != size) return 0;
    if (function == 0x04) in.skip(6);  // Forwarded by a broadcast manager: the original address comes first.
    else if (function != 0x0A && function != 0x0B) return 0;

    // Network layer: only the return address matters, for requests that came through a router.
    const uint32_t version = in.number(1), control = in.number(1);
    if (version != 1 || control & 0x80) return 0;
    if (control & 0x20) {
        in.skip(2);
        in.skip(in.number(1));
    }
    uint32_t sourceNetwork = 0, sourceLength = 0;
    uint8_t source[7] = {};
    if (control & 0x08) {
        sourceNetwork = in.number(2);
        sourceLength = in.number(1);
        if (sourceLength > sizeof source) return 0;
        for (uint32_t i = 0; i < sourceLength; ++i) source[i] = static_cast<uint8_t>(in.number(1));
    }
    if (control & 0x20) in.skip(1);  // Hop count.
    const uint32_t type = in.number(1);
    if (!in.ok()) return 0;

    Writer out(reply, capacity);
    out.number(0x810A, 2);
    out.number(0, 2);  // The length is filled in at the end.
    out.number(1, 1);
    out.number(sourceNetwork ? 0x20 : 0, 1);
    if (sourceNetwork) {
        out.number(sourceNetwork, 2);
        out.number(sourceLength, 1);
        for (uint32_t i = 0; i < sourceLength; ++i) out.number(source[i], 1);
        out.number(0xFF, 1);
    }
    const size_t headerSize = out.size();

    if ((type & 0xF0) == ConfirmedRequest) handleConfirmed(controller, type & 0x08, in, out);
    else if ((type & 0xF0) == UnconfirmedRequest && in.number(1) == WhoIs) handleWhoIs(controller, in, out);

    if (out.size() == headerSize || !out.ok()) return 0;
    reply[2] = static_cast<uint8_t>(out.size() >> 8);
    reply[3] = static_cast<uint8_t>(out.size());
    return out.size();
}

}  // namespace bacnet
