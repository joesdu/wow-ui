/*
 * Emscripten 3.1.56 SjLj compatibility bridge for SkiaSharp.NativeAssets.WebAssembly 3.119.4
 * when linked with .NET 11's Emscripten 6.0.2 toolchain (-fwasm-exceptions).
 *
 * libSkiaSharp.a (built with Emscripten 3.1.56) imports `saveSetjmp` and `testSetjmp`
 * from its embedded libpng/libjpeg error-handling paths. Emscripten 6.0.2 switched to
 * native Wasm SjLj (__wasm_setjmp/__wasm_setjmp_test) and removed the legacy table helpers.
 */

#include <stdint.h>
#include <stdlib.h>

static uint32_t wowui_sjlj_next_id = 1;

uint32_t* saveSetjmp(uint32_t* env, uint32_t label, uint32_t* table, uint32_t size)
{
    uint32_t i = 0;
    uint32_t id = wowui_sjlj_next_id++;
    if (id == 0)
    {
        id = wowui_sjlj_next_id++;
    }

    if (env != NULL)
    {
        *env = id;
    }

    if (table == NULL)
    {
        return NULL;
    }

    /* Walk existing (id, label) pairs while preserving room for the trailing 0 sentinel. */
    while (i + 2 < size)
    {
        if (table[i] == 0)
        {
            table[i] = id;
            table[i + 1] = label;
            table[i + 2] = 0;
            return table;
        }
        i += 2;
    }

    /* Table full: grow dynamically to accommodate deeper nested setjmp frames. */
    uint32_t new_size = size < 4 ? 8 : (size * 2);
    uint32_t* new_table = (uint32_t*)realloc(table, (size_t)new_size * sizeof(uint32_t));
    if (new_table == NULL)
    {
        return table;
    }

    new_table[i] = id;
    new_table[i + 1] = label;
    new_table[i + 2] = 0;
    return new_table;
}

uint32_t testSetjmp(uint32_t id, const uint32_t* table, uint32_t size)
{
    if (table == NULL || id == 0)
    {
        return 0;
    }

    uint32_t i = 0;
    while (i + 1 < size)
    {
        uint32_t curr = table[i];
        if (curr == 0)
        {
            break;
        }
        if (curr == id)
        {
            return table[i + 1];
        }
        i += 2;
    }

    return 0;
}
