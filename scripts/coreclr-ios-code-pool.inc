// Keep executable virtual addresses stable after debugger authorization. Remapping
// an authorized page to another RX address loses iOS execution authorization.
#ifdef TARGET_IOS
#include <pthread.h>
extern "C" void ral_coreclr_code_ready(void*, size_t, volatile int*);
static constexpr size_t RalCodePoolSize = 64 * 1024 * 1024;
static constexpr size_t RalCodeReserveUnit = 65536;
static constexpr size_t RalCodeUnitCount = RalCodePoolSize / RalCodeReserveUnit;
static uint8_t* ral_code_pool_rx;
static uint8_t* ral_code_pool_rw;
static bool ral_code_pool_units[RalCodeUnitCount];
static uint16_t ral_code_pool_lengths[RalCodeUnitCount];
static pthread_mutex_t ral_code_pool_lock = PTHREAD_MUTEX_INITIALIZER;
extern "C" {
__attribute__((used, visibility("default"))) size_t ral_coreclr_pool_reserved_bytes;
}

static bool ral_ios_initialize_code_pool()
{
    void* rx = PAL_VirtualReserveFromExecutableMemoryAllocatorWithinRange(
        nullptr, (void*)SIZE_MAX, RalCodePoolSize, 0);
    if (!rx) return false;
    volatile int authorized = 0;
    if (mprotect(rx, RalCodePoolSize, PROT_READ | PROT_EXEC) == 0)
        ral_coreclr_code_ready(rx, RalCodePoolSize, &authorized);
    if (authorized != 1) { munmap(rx, RalCodePoolSize); return false; }
    void* rw = VMToOSInterface::GetRWMapping(nullptr, rx, 0, RalCodePoolSize);
    if (!rw) { munmap(rx, RalCodePoolSize); return false; }
    ral_code_pool_rx = (uint8_t*)rx;
    ral_code_pool_rw = (uint8_t*)rw;
    return true;
}

static void* ral_ios_reserve_code_pool(size_t size, const void* low, const void* high)
{
    if (!size || size > RalCodePoolSize) return nullptr;
    size_t units = (size + RalCodeReserveUnit - 1) / RalCodeReserveUnit;
    pthread_mutex_lock(&ral_code_pool_lock);
    if (!ral_code_pool_rx && !ral_ios_initialize_code_pool())
    { pthread_mutex_unlock(&ral_code_pool_lock); return nullptr; }
    uintptr_t minimum = (uintptr_t)low;
    uintptr_t maximum = high ? (uintptr_t)high : UINTPTR_MAX;
    for (size_t index = 0; index + units <= RalCodeUnitCount; index++)
    {
        uintptr_t address = (uintptr_t)ral_code_pool_rx + index * RalCodeReserveUnit;
        if (address < minimum || address >= maximum || size > maximum - address) continue;
        bool available = true;
        for (size_t offset = 0; offset < units; offset++)
            if (ral_code_pool_units[index + offset]) { index += offset; available = false; break; }
        if (!available) continue;
        for (size_t offset = 0; offset < units; offset++) ral_code_pool_units[index + offset] = true;
        ral_code_pool_lengths[index] = (uint16_t)units;
        memset(ral_code_pool_rw + index * RalCodeReserveUnit, 0, units * RalCodeReserveUnit);
        ral_coreclr_pool_reserved_bytes += units * RalCodeReserveUnit;
        pthread_mutex_unlock(&ral_code_pool_lock);
        return (void*)address;
    }
    pthread_mutex_unlock(&ral_code_pool_lock);
    return nullptr;
}

static bool ral_ios_code_pool_contains(void* address, size_t size)
{
    uintptr_t value = (uintptr_t)address;
    uintptr_t begin = (uintptr_t)ral_code_pool_rx;
    return begin && value >= begin && value - begin < RalCodePoolSize &&
        size <= RalCodePoolSize - (value - begin);
}

static bool ral_ios_release_code_pool(void* address, size_t size)
{
    if (!ral_ios_code_pool_contains(address, size)) return false;
    size_t offset = (uintptr_t)address - (uintptr_t)ral_code_pool_rx;
    pthread_mutex_lock(&ral_code_pool_lock);
    if (offset % RalCodeReserveUnit == 0)
    {
        size_t index = offset / RalCodeReserveUnit;
        size_t units = ral_code_pool_lengths[index];
        if (units && size <= units * RalCodeReserveUnit)
        {
            for (size_t i = 0; i < units; i++) ral_code_pool_units[index + i] = false;
            ral_code_pool_lengths[index] = 0;
            ral_coreclr_pool_reserved_bytes -= units * RalCodeReserveUnit;
        }
    }
    pthread_mutex_unlock(&ral_code_pool_lock);
    // Retain the authorized mapping, including for an unexpected partial release.
    return true;
}
#endif
