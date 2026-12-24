// A UDP socket that never blocks: a blocking call would hold up every other task of the simulated kernel.
#pragma once

#include <cstddef>
#include <cstdint>

#ifdef _WIN32
#include <winsock2.h>
#include <ws2tcpip.h>
#else
#include <arpa/inet.h>
#include <fcntl.h>
#include <netinet/in.h>
#include <sys/socket.h>
#endif

class UdpSocket {
public:
    using Address = sockaddr_in;

    bool open(uint16_t port) {
#ifdef _WIN32
        WSADATA data;
        WSAStartup(MAKEWORD(2, 2), &data);
#endif
        socket_ = ::socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
        Address address{};
        address.sin_family = AF_INET;
        address.sin_addr.s_addr = htonl(INADDR_ANY);
        address.sin_port = htons(port);
        if (::bind(socket_, reinterpret_cast<sockaddr*>(&address), sizeof address) != 0) return false;
#ifdef _WIN32
        u_long nonBlocking = 1;
        return ioctlsocket(socket_, FIONBIO, &nonBlocking) == 0;
#else
        return fcntl(socket_, F_SETFL, O_NONBLOCK) == 0;
#endif
    }

    // Returns 0 when nothing is waiting.
    size_t receive(uint8_t* data, size_t capacity, Address& sender) {
        socklen_t length = sizeof sender;
        const auto size = ::recvfrom(socket_, reinterpret_cast<char*>(data), static_cast<int>(capacity), 0,
                                     reinterpret_cast<sockaddr*>(&sender), &length);
        return size > 0 ? static_cast<size_t>(size) : 0;
    }

    void send(const uint8_t* data, size_t size, const Address& to) {
        ::sendto(socket_, reinterpret_cast<const char*>(data), static_cast<int>(size), 0,
                 reinterpret_cast<const sockaddr*>(&to), sizeof to);
    }

private:
#ifdef _WIN32
    SOCKET socket_ = INVALID_SOCKET;
#else
    int socket_ = -1;
#endif
};
