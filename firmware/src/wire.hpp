// Bounds-checked reading and writing of BACnet tagged data (ANSI/ASHRAE 135, clause 20.2).
// Both classes keep a failure flag instead of throwing: the parser runs straight through and checks ok() once.
#pragma once

#include <cstddef>
#include <cstdint>
#include <cstring>
#include <string_view>

namespace bacnet {

struct ObjectId {
    uint16_t type = 0;
    uint32_t instance = 0;

    static ObjectId fromRaw(uint32_t raw) { return {static_cast<uint16_t>(raw >> 22), raw & 0x3FFFFF}; }
    uint32_t raw() const { return static_cast<uint32_t>(type) << 22 | (instance & 0x3FFFFF); }
    bool operator==(const ObjectId& other) const { return raw() == other.raw(); }
};

// Application tag numbers.
enum AppTag : uint8_t { Null = 0, Boolean = 1, Unsigned = 2, Real = 4, Text = 7, Bits = 8, Enumerated = 9, Id = 12 };

struct Tag {
    enum class Kind : uint8_t { Application, Context, Opening, Closing };
    Kind kind = Kind::Application;
    uint8_t number = 0;
    uint32_t length = 0;  // Content length in bytes. For an application boolean this is the value itself.

    bool is(Kind k, uint8_t n) const { return kind == k && number == n; }
};

class Reader {
public:
    Reader(const uint8_t* data, size_t size) : at_(data), end_(data + size) {}

    bool ok() const { return ok_; }
    size_t left() const { return static_cast<size_t>(end_ - at_); }
    void fail() {
        ok_ = false;
        at_ = end_;
    }

    // Reads a big-endian number of up to 4 bytes.
    uint32_t number(size_t bytes) {
        if (bytes > 4 || bytes > left()) {
            fail();
            return 0;
        }
        uint32_t value = 0;
        while (bytes--) value = value << 8 | *at_++;
        return value;
    }

    void skip(size_t bytes) {
        if (bytes > left()) return fail();
        at_ += bytes;
    }

    Tag tag() {
        const uint32_t first = number(1);
        Tag t;
        t.number = static_cast<uint8_t>(first >> 4);
        if (t.number == 15) t.number = static_cast<uint8_t>(number(1));
        const uint32_t low = first & 7;
        if (first & 8) {
            t.kind = low == 6 ? Tag::Kind::Opening : low == 7 ? Tag::Kind::Closing : Tag::Kind::Context;
            if (t.kind != Tag::Kind::Context) return t;
        }
        t.length = low;
        if (low == 5) {
            t.length = number(1);
            if (t.length == 254) t.length = number(2);
            else if (t.length == 255) t.length = number(4);
        } else if (low > 5) {
            fail();
        }
        return t;
    }

    bool next(Tag::Kind kind, uint8_t number) const {
        if (left() == 0) return false;
        Reader copy = *this;
        const Tag t = copy.tag();
        return copy.ok() && t.is(kind, number);
    }

    void expect(Tag::Kind kind, uint8_t number) {
        if (!tag().is(kind, number)) fail();
    }

    uint32_t context(uint8_t tagNumber) {
        const Tag t = tag();
        if (!t.is(Tag::Kind::Context, tagNumber) || t.length == 0) fail();
        return number(t.length);
    }

    ObjectId contextId(uint8_t tagNumber) {
        const Tag t = tag();
        if (!t.is(Tag::Kind::Context, tagNumber) || t.length != 4) fail();
        return ObjectId::fromRaw(number(4));
    }

private:
    const uint8_t* at_;
    const uint8_t* end_;
    bool ok_ = true;
};

class Writer {
public:
    Writer(uint8_t* data, size_t capacity) : data_(data), capacity_(capacity) {}

    bool ok() const { return ok_; }
    size_t size() const { return size_; }

    void number(uint32_t value, size_t bytes) {
        if (size_ + bytes > capacity_) {
            ok_ = false;
            return;
        }
        while (bytes--) data_[size_++] = static_cast<uint8_t>(value >> (8 * bytes));
    }

    void open(uint8_t tag) { number(static_cast<uint32_t>(tag << 4 | 0xE), 1); }
    void close(uint8_t tag) { number(static_cast<uint32_t>(tag << 4 | 0xF), 1); }

    void context(uint8_t tag, uint32_t value) {
        number(static_cast<uint32_t>(tag << 4 | 8) | static_cast<uint32_t>(width(value)), 1);
        number(value, width(value));
    }
    void contextId(uint8_t tag, ObjectId id) {
        number(static_cast<uint32_t>(tag << 4 | 8 | 4), 1);
        number(id.raw(), 4);
    }

    void null() { header(Null, 0); }
    void boolean(bool value) { header(Boolean, value ? 1 : 0); }
    void unsignedInt(uint32_t value) { sized(Unsigned, value); }
    void enumerated(uint32_t value) { sized(Enumerated, value); }
    void id(ObjectId value) {
        header(Id, 4);
        number(value.raw(), 4);
    }
    void real(float value) {
        uint32_t bits;
        std::memcpy(&bits, &value, sizeof bits);
        header(Real, 4);
        number(bits, 4);
    }
    void text(std::string_view value) {
        header(Text, static_cast<uint32_t>(value.size() + 1));
        number(0, 1);  // Character set 0 is UTF-8.
        for (char c : value) number(static_cast<uint8_t>(c), 1);
    }
    // Writes a bit string of `count` bits with the listed bits set. Bit 0 comes first on the wire.
    template <size_t N>
    void bits(size_t count, const uint8_t (&set)[N]) {
        const size_t bytes = (count + 7) / 8;
        header(Bits, static_cast<uint32_t>(bytes + 1));
        number(static_cast<uint32_t>(bytes * 8 - count), 1);
        for (size_t b = 0; b < bytes; ++b) {
            uint32_t octet = 0;
            for (uint8_t bit : set)
                if (bit / 8u == b) octet |= 0x80u >> bit % 8;
            number(octet, 1);
        }
    }

private:
    static size_t width(uint32_t value) { return value > 0xFFFFFF ? 4 : value > 0xFFFF ? 3 : value > 0xFF ? 2 : 1; }

    void header(uint8_t tag, uint32_t length) {
        if (length < 5) return number(static_cast<uint32_t>(tag << 4) | length, 1);
        number(static_cast<uint32_t>(tag << 4 | 5), 1);
        if (length < 254) return number(length, 1);
        number(254, 1);
        number(length, 2);
    }
    void sized(uint8_t tag, uint32_t value) {
        header(tag, static_cast<uint32_t>(width(value)));
        number(value, width(value));
    }

    uint8_t* data_;
    size_t capacity_;
    size_t size_ = 0;
    bool ok_ = true;
};

}  // namespace bacnet
