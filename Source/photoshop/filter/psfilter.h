/* The part of the classic Photoshop filter interface (4.0) that this filter uses, declared from its public description.
   64-bit Windows, structures packed on 4 bytes. */
#pragma once
#include <windows.h>
#include <stdint.h>
typedef unsigned char PSBool; typedef int32_t PSFixed; typedef void **PSHandle;
typedef struct { int16_t v, h; } PSPoint; typedef struct { int16_t top, left, bottom, right; } PSRect; typedef struct { uint16_t r, g, b; } PSRGB;
typedef struct { int16_t version, count; PSHandle (*newProc)(int32_t); void (*disposeProc)(PSHandle); int32_t (*getSize)(PSHandle); int16_t (*setSize)(PSHandle, int32_t); char *(*lock)(PSHandle, PSBool); void (*unlock)(PSHandle); } HandleProcs;
typedef struct { HWND hwnd; } PlatformData;
#pragma pack(push, 4)
typedef struct {
  int32_t serial; PSBool (*abortProc)(void); void (*progressProc)(int32_t, int32_t); PSHandle parameters; PSPoint imageSize; int16_t planes; PSRect filterRect; PSRGB background, foreground; int32_t maxSpace, bufferSpace;
  PSRect inRect; int16_t inLoPlane, inHiPlane; PSRect outRect; int16_t outLoPlane, outHiPlane; void *inData; int32_t inRowBytes; void *outData; int32_t outRowBytes;
  PSBool isFloating, haveMask, autoMask; PSRect maskRect; void *maskData; int32_t maskRowBytes; uint8_t backColor[4], foreColor[4]; uint32_t hostSig; void *hostProcs;
  int16_t imageMode; PSFixed imageHRes, imageVRes; PSPoint floatCoord, wholeSize; PSFixed monitor[10];
  PlatformData *platformData; void *bufferProcs, *resourceProcs, *processEvent, *displayPixels; HandleProcs *handleProcs;
  PSBool supportsDummyChannels, supportsAlternateLayouts; int16_t wantLayout; int16_t filterCase, dummyPlaneValue; void *premiereHook; int16_t (*advanceState)(void);
  PSBool supportsAbsolute, wantsAbsolute; void *getPropertyObsolete; PSBool cannotUndo, supportsPadding; int16_t inputPadding, outputPadding, maskPadding; uint8_t samplingSupport, reservedByte; PSFixed inputRate, maskRate; void *colorServices;
  int16_t inLayerPlanes, inTransparencyMask, inLayerMasks, inInvertedLayerMasks, inNonLayerPlanes, outLayerPlanes, outTransparencyMask, outLayerMasks, outInvertedLayerMasks, outNonLayerPlanes, absLayerPlanes, absTransparencyMask, absLayerMasks, absInvertedLayerMasks, absNonLayerPlanes, inPreDummyPlanes, inPostDummyPlanes, outPreDummyPlanes, outPostDummyPlanes;
  int32_t inColumnBytes, inPlaneBytes, outColumnBytes, outPlaneBytes; void *imageServicesProcs, *propertyProcs; int16_t inTileHeight, inTileWidth; PSPoint inTileOrigin; int16_t absTileHeight, absTileWidth; PSPoint absTileOrigin; int16_t outTileHeight, outTileWidth; PSPoint outTileOrigin; int16_t maskTileHeight, maskTileWidth; PSPoint maskTileOrigin;
  void *descriptorParameters; uint8_t *errorString; void *channelPortProcs, *documentInfo; void *sSPBasic, *plugInRef; int32_t depth;
  PSHandle iccProfileData; int32_t iccProfileSize, canUseICCProfiles; uint8_t reserved[54];
} FilterRecord;
#pragma pack(pop)
enum { selAbout = 0, selParameters, selPrepare, selStart, selContinue, selFinish }; enum { modeRGB = 3, modeRGB48 = 11, errCancel = -128, errString = -30902 };
