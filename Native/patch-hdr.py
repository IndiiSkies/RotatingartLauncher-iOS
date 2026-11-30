"""Apply the version-checked Ather2D HDR extension to the fetched FNA3D source."""
import json,pathlib,sys
source=pathlib.Path(sys.argv[1]);native=pathlib.Path(__file__).resolve().parent
shader=(native/'HDRLighting.metal').read_text()
(source/'src/HDRLightingShader.h').write_text('/* Generated from HDRLighting.metal. */\nstatic const char RAL_HDR_SHADER[] = '+json.dumps(shader)+';\n')
path=source/'src/FNA3D_Driver_SDL.c';text=path.read_text()
if '#include "HDRLighting.h"' not in text:
    def replace(old,new,count=1):
        global text
        if text.count(old)!=count:raise RuntimeError('FNA3D HDR anchor changed: '+old[:90])
        text=text.replace(old,new)
    replace('static void SDLGPU_SwapBuffers(', '#include "HDRLighting.h"\n\nstatic void SDLGPU_SwapBuffers(')
    call='\tSDLGPU_INTERNAL_CreateFauxBackbuffer(\n\t\trenderer,\n\t\tpresentationParameters\n\t);'
    replace(call,'\tRAL_HDRConfigure(renderer, presentationParameters);\n'+call,2)
    anchor='\tresult->driverData = (FNA3D_Renderer*) renderer;'
    replace(anchor,anchor+'\n\tRAL_HDRConfigure(renderer, presentationParameters);')
    blit='\t\tSDL_BlitGPUTexture(\n\t\t\trenderer->renderCommandBuffer,\n\t\t\t&blitInfo\n\t\t);'
    replace(blit,'\t\tif (!RAL_HDRPresent(renderer, swapchainTexture, destinationRectangle))\n\t\t{\n'+blit+'\n\t\t}')
    destroy='static void SDLGPU_DestroyDevice(FNA3D_Device *device)\n{'
    replace(destroy,destroy+'\n\tRAL_HDRDestroy();')
    path.write_text(text)
# Include through the build tree; reconfiguration refreshes source/header changes.
(source/'src/HDRLighting.h').write_text((native/'HDRLighting.h').read_text())
