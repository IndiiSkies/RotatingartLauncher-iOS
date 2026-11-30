#import <Foundation/Foundation.h>
#import <Metal/Metal.h>
#include <math.h>

static void Check(BOOL pass,NSString *message){if(!pass){NSLog(@"FAIL: %@",message);exit(1);}}
static id<MTLTexture> Texture(id<MTLDevice> device)
{
    MTLTextureDescriptor *d=[MTLTextureDescriptor texture2DDescriptorWithPixelFormat:MTLPixelFormatRGBA16Float width:4 height:1 mipmapped:NO];
    d.storageMode=MTLStorageModeShared;d.usage=MTLTextureUsageShaderRead|MTLTextureUsageRenderTarget;
    return [device newTextureWithDescriptor:d];
}
static void Draw(id<MTLDevice> device,id<MTLCommandQueue> queue,id<MTLLibrary> library,NSString *fragment,id<MTLTexture> source,id<MTLTexture> light,id<MTLTexture> target,float parameter)
{
    NSError *error=nil;MTLRenderPipelineDescriptor *p=[MTLRenderPipelineDescriptor new];
    p.vertexFunction=[library newFunctionWithName:@"RALHDRVertexMain"];p.fragmentFunction=[library newFunctionWithName:fragment];
    p.colorAttachments[0].pixelFormat=MTLPixelFormatRGBA16Float;
    id<MTLRenderPipelineState> pipeline=[device newRenderPipelineStateWithDescriptor:p error:&error];Check(pipeline!=nil,error.description);
    MTLRenderPassDescriptor *pass=[MTLRenderPassDescriptor renderPassDescriptor];
    pass.colorAttachments[0].texture=target;pass.colorAttachments[0].loadAction=MTLLoadActionClear;pass.colorAttachments[0].storeAction=MTLStoreActionStore;
    MTLSamplerDescriptor *s=[MTLSamplerDescriptor new];s.minFilter=MTLSamplerMinMagFilterLinear;s.magFilter=MTLSamplerMinMagFilterLinear;
    s.sAddressMode=MTLSamplerAddressModeClampToEdge;s.tAddressMode=MTLSamplerAddressModeClampToEdge;
    id<MTLSamplerState> sampler=[device newSamplerStateWithDescriptor:s];
    id<MTLCommandBuffer> command=[queue commandBuffer];id<MTLRenderCommandEncoder> encoder=[command renderCommandEncoderWithDescriptor:pass];
    [encoder setRenderPipelineState:pipeline];[encoder setFragmentTexture:source atIndex:0];[encoder setFragmentSamplerState:sampler atIndex:0];
    float uniform[4]={parameter,0,0,0};
    if(light){[encoder setFragmentTexture:light atIndex:1];[encoder setFragmentSamplerState:sampler atIndex:1];uniform[0]=0;uniform[2]=1;uniform[3]=1;}
    [encoder setFragmentBytes:uniform length:sizeof(uniform) atIndex:0];
    [encoder drawPrimitives:MTLPrimitiveTypeTriangle vertexStart:0 vertexCount:3];[encoder endEncoding];[command commit];[command waitUntilCompleted];
    Check(command.status==MTLCommandBufferStatusCompleted,command.error.description);
}
int main(int argc,const char **argv){@autoreleasepool{
    id<MTLDevice> device=MTLCreateSystemDefaultDevice();Check(device!=nil,@"Metal GPU unavailable");
    NSError *error=nil;NSString *source=[NSString stringWithContentsOfFile:@(argv[1]) encoding:NSUTF8StringEncoding error:&error];Check(source!=nil,error.description);
    id<MTLLibrary> library=[device newLibraryWithSource:source options:nil error:&error];Check(library!=nil,error.description);
    id<MTLCommandQueue> queue=[device newCommandQueue];id<MTLTexture> scene=Texture(device),light=Texture(device),world=Texture(device),display=Texture(device);
    _Float16 colors[16]={0,0,0,1, .25,.25,.25,1, 1,1,1,1, 1,1,1,1};
    _Float16 lights[16]={4,4,4,1, .5,.5,.5,1, 3,3,3,1, 1,1,1,1};
    [scene replaceRegion:MTLRegionMake2D(0,0,4,1) mipmapLevel:0 withBytes:colors bytesPerRow:32];
    [light replaceRegion:MTLRegionMake2D(0,0,4,1) mipmapLevel:0 withBytes:lights bytesPerRow:32];
    Draw(device,queue,library,@"RALHDRWorldMain",scene,light,world,0);
    _Float16 values[16];[world getBytes:values bytesPerRow:32 fromRegion:MTLRegionMake2D(0,0,4,1) mipmapLevel:0];
    Check(values[0]==0,@"world pass lifted black");Check(fabsf((float)values[4]-.25f)<.001,@"world pass changed sub-white light");
    Check(fabsf((float)values[8]-3)<.005,@"raw HDR light did not survive FP16 world pass");
    Draw(device,queue,library,@"RALHDRPresentMain",world,nil,display,4);
    [display getBytes:values bytesPerRow:32 fromRegion:MTLRegionMake2D(0,0,4,1) mipmapLevel:0];
    Check(values[0]==0,@"presentation lifted black");Check(values[8]>1 && values[8]<=4,@"HDR peak outside display headroom");
    Check(fabsf((float)values[12]-1)<.001,@"SDR white/HUD reference changed");
    Draw(device,queue,library,@"RALHDRPresentMain",world,nil,display,1);
    [display getBytes:values bytesPerRow:32 fromRegion:MTLRegionMake2D(0,0,4,1) mipmapLevel:0];
    Check(values[8]<=1,@"headroom loss did not fall back to SDR range");
    puts("PASS: actual Metal HDR shaders preserve black and SDR white, retain raw light above 1, and respect changing display headroom");
}return 0;}
