/* Ather2D extension to FNA3D's SDL GPU driver. Included after its renderer helpers. */
#include "HDRLightingShader.h"
extern double RAL_HDRPotentialHeadroom(void);
extern double RAL_HDRCurrentHeadroom(void);

typedef struct RAL_HDRState
{
    SDL_GPUDevice *device;
    SDL_GPUShader *vertex, *world, *present;
    SDL_GPUGraphicsPipeline *worldPipeline, *presentPipeline;
    SDL_GPUSampler *sampler;
    SDL_GPUTexture *scene, *light;
    SDL_GPUTransferBuffer *upload;
    uint32_t width,height,gridWidth,gridHeight;
    bool failed;
} RAL_HDRState;
static RAL_HDRState ralHDR;
static void SDLGPU_SwapBuffers(FNA3D_Renderer *,FNA3D_Rect *,FNA3D_Rect *,void *);
static bool RAL_HDRInitialize(SDLGPU_Renderer *renderer);

static bool RAL_HDRRequested(void)
{
    return SDL_GetHintBoolean("RAL_HDR_LIGHTING",false);
}

static void RAL_HDRConfigure(SDLGPU_Renderer *renderer,FNA3D_PresentationParameters *pp)
{
    if(!RAL_HDRRequested())return;
    if(SDL_WindowSupportsGPUSwapchainComposition(renderer->device,pp->deviceWindowHandle,SDL_GPU_SWAPCHAINCOMPOSITION_HDR_EXTENDED_LINEAR) &&
       SDL_GPUTextureSupportsFormat(renderer->device,SDL_GPU_TEXTUREFORMAT_R16G16B16A16_FLOAT,SDL_GPU_TEXTURETYPE_2D,
          SDL_GPU_TEXTUREUSAGE_SAMPLER|SDL_GPU_TEXTUREUSAGE_COLOR_TARGET) && RAL_HDRInitialize(renderer))
    {
        pp->backBufferFormat=FNA3D_SURFACEFORMAT_HALFVECTOR4;
        SDL_SetHint("FNA3D_ENABLE_HDR_COLORSPACE","1");
        FNA3D_LogInfo("RAL HDR: FP16 world buffer and extended-linear Metal output enabled");
    }
    else
    {
        SDL_SetHint("RAL_HDR_LIGHTING","0");
        SDL_SetHint("FNA3D_ENABLE_HDR_COLORSPACE","0");
        FNA3D_LogWarn("RAL HDR: display or FP16 target unsupported; using SDR");
    }
}

static void RAL_HDRDestroy(void)
{
    SDL_GPUDevice *d=ralHDR.device;
    if(d)
    {
        if(ralHDR.scene)SDL_ReleaseGPUTexture(d,ralHDR.scene);
        if(ralHDR.light)SDL_ReleaseGPUTexture(d,ralHDR.light);
        if(ralHDR.upload)SDL_ReleaseGPUTransferBuffer(d,ralHDR.upload);
        if(ralHDR.worldPipeline)SDL_ReleaseGPUGraphicsPipeline(d,ralHDR.worldPipeline);
        if(ralHDR.presentPipeline)SDL_ReleaseGPUGraphicsPipeline(d,ralHDR.presentPipeline);
        if(ralHDR.sampler)SDL_ReleaseGPUSampler(d,ralHDR.sampler);
        if(ralHDR.vertex)SDL_ReleaseGPUShader(d,ralHDR.vertex);
        if(ralHDR.world)SDL_ReleaseGPUShader(d,ralHDR.world);
        if(ralHDR.present)SDL_ReleaseGPUShader(d,ralHDR.present);
    }
    SDL_zero(ralHDR);
}

static SDL_GPUShader *RAL_HDRShader(SDL_GPUDevice *device,const char *entry,SDL_GPUShaderStage stage,uint32_t samplers)
{
    SDL_GPUShaderCreateInfo info={0};
    info.code=(const Uint8*)RAL_HDR_SHADER;info.code_size=sizeof(RAL_HDR_SHADER)-1;
    info.entrypoint=entry;info.format=SDL_GPU_SHADERFORMAT_MSL;info.stage=stage;
    info.num_samplers=samplers;info.num_uniform_buffers=stage==SDL_GPU_SHADERSTAGE_FRAGMENT?1:0;
    return SDL_CreateGPUShader(device,&info);
}

static bool RAL_HDRInitialize(SDLGPU_Renderer *renderer)
{
    if(ralHDR.device==renderer->device)return !ralHDR.failed;
    RAL_HDRDestroy();ralHDR.device=renderer->device;
    ralHDR.vertex=RAL_HDRShader(renderer->device,"RALHDRVertexMain",SDL_GPU_SHADERSTAGE_VERTEX,0);
    ralHDR.world=RAL_HDRShader(renderer->device,"RALHDRWorldMain",SDL_GPU_SHADERSTAGE_FRAGMENT,2);
    ralHDR.present=RAL_HDRShader(renderer->device,"RALHDRPresentMain",SDL_GPU_SHADERSTAGE_FRAGMENT,1);
    if(!ralHDR.vertex||!ralHDR.world||!ralHDR.present)goto failed;
    SDL_GPUColorTargetDescription target={0};target.format=SDL_GPU_TEXTUREFORMAT_R16G16B16A16_FLOAT;
    SDL_GPUGraphicsPipelineCreateInfo pipeline={0};
    pipeline.vertex_shader=ralHDR.vertex;pipeline.fragment_shader=ralHDR.world;
    pipeline.primitive_type=SDL_GPU_PRIMITIVETYPE_TRIANGLELIST;
    pipeline.target_info.num_color_targets=1;pipeline.target_info.color_target_descriptions=&target;
    pipeline.multisample_state.sample_count=SDL_GPU_SAMPLECOUNT_1;
    ralHDR.worldPipeline=SDL_CreateGPUGraphicsPipeline(renderer->device,&pipeline);
    pipeline.fragment_shader=ralHDR.present;
    ralHDR.presentPipeline=SDL_CreateGPUGraphicsPipeline(renderer->device,&pipeline);
    SDL_GPUSamplerCreateInfo sampler={0};sampler.min_filter=SDL_GPU_FILTER_LINEAR;sampler.mag_filter=SDL_GPU_FILTER_LINEAR;
    sampler.address_mode_u=SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE;sampler.address_mode_v=SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE;
    sampler.address_mode_w=SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE;
    ralHDR.sampler=SDL_CreateGPUSampler(renderer->device,&sampler);
    if(!ralHDR.worldPipeline||!ralHDR.presentPipeline||!ralHDR.sampler)goto failed;
    return true;
failed:
    ralHDR.failed=true;FNA3D_LogError("RAL HDR initialization failed: %s",SDL_GetError());return false;
}

static SDL_GPUTexture *RAL_HDRTexture(SDL_GPUDevice *device,uint32_t width,uint32_t height,SDL_GPUTextureUsageFlags usage)
{
    SDL_GPUTextureCreateInfo info={0};info.type=SDL_GPU_TEXTURETYPE_2D;
    info.format=SDL_GPU_TEXTUREFORMAT_R16G16B16A16_FLOAT;info.usage=usage;
    info.width=width;info.height=height;info.layer_count_or_depth=1;info.num_levels=1;info.sample_count=SDL_GPU_SAMPLECOUNT_1;
    return SDL_CreateGPUTexture(device,&info);
}

static bool RAL_HDRDraw(SDLGPU_Renderer *renderer,SDL_GPUTexture *target,SDL_GPUTexture *source,bool world,const float *uniform,const SDL_Rect *destination)
{
    SDL_GPUColorTargetInfo color={0};color.texture=target;color.load_op=SDL_GPU_LOADOP_LOAD;color.store_op=SDL_GPU_STOREOP_STORE;
    SDL_GPURenderPass *pass=SDL_BeginGPURenderPass(renderer->renderCommandBuffer,&color,1,NULL);
    if(!pass)return false;
    SDL_BindGPUGraphicsPipeline(pass,world?ralHDR.worldPipeline:ralHDR.presentPipeline);
    SDL_GPUTextureSamplerBinding samplers[2]={{source,ralHDR.sampler},{ralHDR.light,ralHDR.sampler}};
    SDL_BindGPUFragmentSamplers(pass,0,samplers,world?2:1);
    if(destination)
    {
        SDL_GPUViewport viewport={(float)destination->x,(float)destination->y,(float)destination->w,(float)destination->h,0,1};
        SDL_SetGPUViewport(pass,&viewport);
    }
    SDL_PushGPUFragmentUniformData(renderer->renderCommandBuffer,0,uniform,16);
    SDL_DrawGPUPrimitives(pass,3,1,0,0);SDL_EndGPURenderPass(pass);
    return true;
}

// Called once after the world sprites have been flushed, before the HUD.
SDL_DECLSPEC int RAL_HDRApply(FNA3D_Device *device,const uint16_t *pixels,int width,int height,const float *gridUV)
{
    if(!RAL_HDRRequested()||!device||device->SwapBuffers!=SDLGPU_SwapBuffers||!pixels||width<=0||height<=0||width>1024||height>1024)return 0;
    SDLGPU_Renderer *renderer=(SDLGPU_Renderer*)device->driverData;
    if(!RAL_HDRInitialize(renderer))return 0;
    SDL_LockMutex(renderer->commandLock);
    SDLGPU_INTERNAL_EndRenderPass(renderer);
    uint32_t w=renderer->fauxBackbufferColorTexture->createInfo.width,h=renderer->fauxBackbufferColorTexture->createInfo.height;
    if(ralHDR.width!=w||ralHDR.height!=h)
    {
        if(ralHDR.scene)SDL_ReleaseGPUTexture(renderer->device,ralHDR.scene);
        ralHDR.scene=RAL_HDRTexture(renderer->device,w,h,SDL_GPU_TEXTUREUSAGE_SAMPLER|SDL_GPU_TEXTUREUSAGE_COLOR_TARGET);
        ralHDR.width=w;ralHDR.height=h;
    }
    if(ralHDR.gridWidth!=(uint32_t)width||ralHDR.gridHeight!=(uint32_t)height)
    {
        if(ralHDR.light)SDL_ReleaseGPUTexture(renderer->device,ralHDR.light);
        if(ralHDR.upload)SDL_ReleaseGPUTransferBuffer(renderer->device,ralHDR.upload);
        ralHDR.light=RAL_HDRTexture(renderer->device,width,height,SDL_GPU_TEXTUREUSAGE_SAMPLER);
        SDL_GPUTransferBufferCreateInfo transfer={0};transfer.usage=SDL_GPU_TRANSFERBUFFERUSAGE_UPLOAD;transfer.size=width*height*8;
        ralHDR.upload=SDL_CreateGPUTransferBuffer(renderer->device,&transfer);
        ralHDR.gridWidth=width;ralHDR.gridHeight=height;
    }
    if(!ralHDR.scene||!ralHDR.light||!ralHDR.upload)goto failed;
    void *mapped=SDL_MapGPUTransferBuffer(renderer->device,ralHDR.upload,true);
    if(!mapped)goto failed;
    SDL_memcpy(mapped,pixels,width*height*8);SDL_UnmapGPUTransferBuffer(renderer->device,ralHDR.upload);
    SDLGPU_INTERNAL_BeginCopyPass(renderer);
    SDL_GPUTextureTransferInfo transfer={0};transfer.transfer_buffer=ralHDR.upload;transfer.pixels_per_row=width;transfer.rows_per_layer=height;
    SDL_GPUTextureRegion region={0};region.texture=ralHDR.light;region.w=width;region.h=height;region.d=1;
    SDL_UploadToGPUTexture(renderer->copyPass,&transfer,&region,true);
    SDL_GPUBlitInfo copy={0};copy.source.texture=renderer->fauxBackbufferColorTexture->texture;copy.source.w=w;copy.source.h=h;
    copy.destination.texture=ralHDR.scene;copy.destination.w=w;copy.destination.h=h;
    copy.load_op=SDL_GPU_LOADOP_DONT_CARE;copy.filter=SDL_GPU_FILTER_NEAREST;copy.cycle=true;
    SDL_BlitGPUTexture(renderer->renderCommandBuffer,&copy);
    if(!RAL_HDRDraw(renderer,renderer->fauxBackbufferColorTexture->texture,ralHDR.scene,true,gridUV,NULL))goto failed;
    renderer->needVertexBufferBind=1;renderer->needVertexSamplerBind=1;renderer->needFragmentSamplerBind=1;
    SDL_UnlockMutex(renderer->commandLock);return 1;
failed:
    FNA3D_LogError("RAL HDR world pass failed: %s",SDL_GetError());
    SDL_UnlockMutex(renderer->commandLock);return 0;
}

static bool RAL_HDRPresent(SDLGPU_Renderer *renderer,SDL_GPUTexture *swapchain,const FNA3D_Rect *destination)
{
    if(!RAL_HDRRequested()||!RAL_HDRInitialize(renderer))return false;
    float display[4]={(float)RAL_HDRCurrentHeadroom(),0,0,0};
    SDL_Rect rect;if(destination){rect.x=destination->x;rect.y=destination->y;rect.w=destination->w;rect.h=destination->h;}
    return RAL_HDRDraw(renderer,swapchain,renderer->fauxBackbufferColorTexture->texture,false,display,destination?&rect:NULL);
}
