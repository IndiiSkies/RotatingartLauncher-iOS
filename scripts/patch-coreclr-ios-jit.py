"""Independent iOS W^X adaptation of the pinned upstream CoreCLR runtime."""
from pathlib import Path
import sys

root = Path(sys.argv[1])

def edit(relative, old, new, count=1):
    path = root / relative
    text = path.read_text()
    if new in text:
        return
    if text.count(old) != count:
        raise SystemExit(f"Unexpected upstream code: {relative}: {old[:70]}")
    path.write_text(text.replace(old, new))

edit('src/coreclr/utilcode/executableallocator.cpp',
     '#if defined(HOST_APPLE) && defined(HOST_ARM64) || defined(HOST_WASM)',
     '#if (defined(HOST_APPLE) && defined(HOST_ARM64) && !defined(HOST_IOS)) || defined(HOST_WASM)')
edit('src/coreclr/inc/executableallocator.h',
     '#if defined(HOST_APPLE) && defined(HOST_ARM64)',
     '#if defined(HOST_APPLE) && defined(HOST_ARM64) && !defined(HOST_IOS)', 2)
edit('src/coreclr/pal/src/map/virtual.cpp',
     '#if defined(HOST_APPLE) && defined(HOST_ARM64) && !defined(HOST_OSX)',
     '#if defined(HOST_APPLE) && defined(HOST_ARM64) && !defined(HOST_OSX) && !defined(HOST_IOS)', 2)
edit('src/coreclr/pal/src/map/virtual.cpp',
     '#ifdef __APPLE__\n    if ((fAllocationType & MEM_RESERVE_EXECUTABLE) && IsRunningOnMojaveHardenedRuntime())',
     '#if defined(__APPLE__) && !defined(HOST_IOS)\n    if ((fAllocationType & MEM_RESERVE_EXECUTABLE) && IsRunningOnMojaveHardenedRuntime())')
edit('src/coreclr/pal/src/map/virtual.cpp',
     'PALAPI VOID PAL_JitWriteProtect(bool writeEnable)\n{',
     'PALAPI VOID PAL_JitWriteProtect(bool writeEnable)\n{\n#ifdef HOST_IOS\n    return; // iOS uses separate RX and RW mappings, not pthread JIT protection.\n#else')
edit('src/coreclr/pal/src/map/virtual.cpp',
     '}\n#endif // HOST_APPLE && HOST_ARM64',
     '#endif // HOST_IOS\n}\n#endif // HOST_APPLE && HOST_ARM64')
edit('src/coreclr/minipal/Unix/doublemapping.cpp',
     'bool IsMapJitFlagNeeded()\n{',
     'bool IsMapJitFlagNeeded()\n{\n#ifdef TARGET_IOS\n    return false; // iOS uses RX pages with distinct writable Mach aliases.\n#endif')
edit('src/coreclr/minipal/Unix/doublemapping.cpp',
     '#ifdef TARGET_AMD64\n    vm_address_t startRW;',
     '#if defined(TARGET_AMD64) || defined(TARGET_IOS)\n    vm_address_t startRW;')

mapping_path = root / 'src/coreclr/minipal/Unix/doublemapping.cpp'
mapping = mapping_path.read_text()
empty_hook = '__asm__ volatile ("" : : "r"(memory), "r"(length), "r"(ready) : "memory");'
unique_hook = '__asm__ volatile ("mov x16, #0x5241\\n eor x16, x16, %0\\n eor x16, x16, %1\\n eor x16, x16, %2" : : "r"(memory), "r"(length), "r"(ready) : "x16", "memory");'
if empty_hook in mapping:
    mapping_path.write_text(mapping.replace(empty_hook, unique_hook))

hook = '''
#if defined(TARGET_IOS)
extern "C" void ral_coreclr_code_ready(void* memory, size_t length, volatile int* ready);
extern "C" __attribute__((noinline, used)) void
ral_coreclr_code_ready(void* memory, size_t length, volatile int* ready)
{
    // Preserve an ABI boundary for debugger authorization of newly committed RX pages.
    __asm__ volatile ("mov x16, #0x5241\\n eor x16, x16, %0\\n eor x16, x16, %1\\n eor x16, x16, %2" : : "r"(memory), "r"(length), "r"(ready) : "x16", "memory");
}
#endif

'''
if 'ral_coreclr_code_ready(void* memory, size_t length, volatile int* ready)\n{' not in mapping_path.read_text():
 edit('src/coreclr/minipal/Unix/doublemapping.cpp',
     'void *VMToOSInterface::CommitDoubleMappedMemory(void* pStart, size_t size, bool isExecutable)',
     hook + 'void *VMToOSInterface::CommitDoubleMappedMemory(void* pStart, size_t size, bool isExecutable)')
if 'ral_coreclr_code_ready(pStart, size, &authorized);' not in mapping_path.read_text():
 edit('src/coreclr/minipal/Unix/doublemapping.cpp',
     '''    return pStart;
}

bool VMToOSInterface::ReleaseDoubleMappedMemory''',
     '''#ifdef TARGET_IOS
    if (isExecutable)
    {
        volatile int authorized = 0;
        ral_coreclr_code_ready(pStart, size, &authorized);
        if (authorized != 1)
            return NULL; // Fail closed when the JIT debugger helper is missing.
    }
#endif
    return pStart;
}

bool VMToOSInterface::ReleaseDoubleMappedMemory''')

edit('src/coreclr/pal/src/exception/seh-unwind.cpp',
     '    winContext->Pc = winContext->Pc & 0x7fffffffffffull;',
     '''#ifdef HOST_IOS
    // iOS PAC bits can occupy addresses below the macOS 47-bit mask.
    // XPACLRI (HINT #7) strips instruction PAC using the hardware VA layout;
    // it is a harmless hint on CPUs without pointer authentication. Preserve LR.
    DWORD64 canonicalPC;
    __asm__ volatile ("mov x16, x30\\n mov x30, %1\\n hint #7\\n mov %0, x30\\n mov x30, x16"
                      : "=r"(canonicalPC) : "r"(winContext->Pc) : "x16", "x30");
    winContext->Pc = canonicalPC;
#else
    winContext->Pc = winContext->Pc & 0x7fffffffffffull;
#endif''')

# ReadyToRun framework images are copied into anonymous mappings on iOS. After
# relocation, authorize only their page-aligned executable sections, never data.
image_hook = '''
#ifdef HOST_IOS
extern "C" void ral_coreclr_code_ready(void*, size_t, volatile int*);
static void ral_ios_authorize_image_code(const BYTE* base, const IMAGE_NT_HEADERS* headers)
{
    const IMAGE_SECTION_HEADER* sections = IMAGE_FIRST_SECTION(headers);
    for (unsigned index = 0; index < VAL16(headers->FileHeader.NumberOfSections); index++)
    {
        const auto& section = sections[index];
        if (!(section.Characteristics & IMAGE_SCN_MEM_EXECUTE) || !section.Misc.VirtualSize)
            continue;
        uintptr_t address = (uintptr_t)base + VAL32(section.VirtualAddress);
        size_t length = (VAL32(section.Misc.VirtualSize) + 16383u) & ~(size_t)16383u;
        if (address % 16384 || (section.Characteristics & IMAGE_SCN_MEM_WRITE))
            ThrowHR(COR_E_BADIMAGEFORMAT);
        DWORD previousProtection;
        if (!ClrVirtualProtect((void*)address, length, PAGE_EXECUTE_READ, &previousProtection))
            ThrowLastError();
        volatile int authorized = 0;
        ral_coreclr_code_ready((void*)address, length, &authorized);
        if (authorized != 1) ThrowHR(E_ACCESSDENIED);
    }
}
#endif

'''
edit('src/coreclr/vm/peimagelayout.cpp',
     'ConvertedImageLayout::ConvertedImageLayout(FlatImageLayout* source, bool disableMapping)',
     image_hook + 'ConvertedImageLayout::ConvertedImageLayout(FlatImageLayout* source, bool disableMapping)')
image_path = root / 'src/coreclr/vm/peimagelayout.cpp'
image_path.write_text(image_path.read_text().replace(
    'ral_ios_authorize_image_code(GetBase(), FindNTHeaders());',
    'ral_ios_authorize_image_code((const BYTE*)GetBase(), FindNTHeaders());'))
edit('src/coreclr/vm/peimagelayout.cpp',
     'defined(__APPLE__) && defined(HOST_ARM64)',
     'defined(__APPLE__) && defined(HOST_ARM64) && !defined(HOST_IOS)', 4)
edit('src/coreclr/vm/peimagelayout.cpp',
     '''#else
                    // On SELinux, we cannot change protection''',
     '''#elif !defined(HOST_IOS)
                    // On SELinux, we cannot change protection''')
edit('src/coreclr/vm/peimagelayout.cpp',
     '''        ApplyBaseRelocations(relocationMustWriteCopy);

        // Check if there is a static function table''',
     '''        ApplyBaseRelocations(relocationMustWriteCopy);
#ifdef HOST_IOS
        ral_ios_authorize_image_code((const BYTE*)GetBase(), FindNTHeaders());
#endif

        // Check if there is a static function table''')
print('Applied independent CoreCLR iOS RX/RW mapping adaptation')

# Preauthorize stable virtual addresses and reuse them without debugger stops.
pool = Path(__file__).with_name('coreclr-ios-code-pool.inc').read_text()
pool_start = '// RAL_IOS_CODE_POOL_BEGIN\n'
pool_end = '// RAL_IOS_CODE_POOL_END\n'
mapping = mapping_path.read_text()
if pool_start in mapping:
    start = mapping.index(pool_start)
    end = mapping.index(pool_end, start) + len(pool_end)
    mapping = mapping[:start] + mapping[end:]
signature = 'void* VMToOSInterface::ReserveDoubleMappedMemory(void *mapperHandle, size_t offset, size_t size, const void *rangeStart, const void* rangeEnd)'
index = mapping.index(signature)
mapping = mapping[:index] + pool_start + pool + '\n' + pool_end + mapping[index:]
mapping = mapping.replace('#ifdef TARGET_IOS\n    if (isExecutable && ral_ios_commit_code_from_pool(pStart, size)) return pStart;\n#endif\n', '')
mapping = mapping.replace('#ifdef TARGET_IOS\n    ral_ios_release_code_pages(pStart, size);\n#endif', '')
if mapping != mapping_path.read_text(): mapping_path.write_text(mapping)
edit('src/coreclr/minipal/Unix/doublemapping.cpp', signature + '\n{', signature + """
{
#ifdef TARGET_IOS
    if (void* pooled = ral_ios_reserve_code_pool(size, rangeStart, rangeEnd)) return pooled;
#endif""")
edit('src/coreclr/minipal/Unix/doublemapping.cpp',
     '    if (isExecutable)\n    {\n        volatile int authorized = 0;',
     '    if (isExecutable)\n    {\n        if (ral_ios_code_pool_contains(pStart, size)) return pStart;\n        volatile int authorized = 0;')
edit('src/coreclr/minipal/Unix/doublemapping.cpp',
     """bool VMToOSInterface::ReleaseDoubleMappedMemory(void *mapperHandle, void* pStart, size_t offset, size_t size)
{""",
     """bool VMToOSInterface::ReleaseDoubleMappedMemory(void *mapperHandle, void* pStart, size_t offset, size_t size)
{
#ifdef TARGET_IOS
    if (ral_ios_release_code_pool(pStart, size)) return true;
#endif""")
