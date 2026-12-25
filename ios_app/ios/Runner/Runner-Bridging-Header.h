#import "GeneratedPluginRegistrant.h"

// Shared C ABI of the portable native core (ncnn upscale / RIFE / dedup /
// post-processing) and the ALH Frame interpolation kernel. Both headers are
// plain C and stay free of Apple types; Swift sees them through this bridge.
#import "Native/alh_engine.h"
#import "Native/alh_api.h"
