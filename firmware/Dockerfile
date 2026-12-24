# The simulated room controller: one static program and nothing else.
FROM debian:trixie-slim AS build
RUN apt-get update && apt-get install -y --no-install-recommends g++ cmake ninja-build git ca-certificates
WORKDIR /src
COPY . .
RUN cmake -B /build -G Ninja -DCMAKE_BUILD_TYPE=Release -DPLENUM_NO_TESTS=ON -DCMAKE_EXE_LINKER_FLAGS=-static && cmake --build /build --target plenum-controller

FROM scratch
COPY --from=build /build/plenum-controller /
USER 1000
ENTRYPOINT ["/plenum-controller"]
