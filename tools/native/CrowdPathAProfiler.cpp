#include <cstddef>
#include <cstdint>
#include <IUnityInterface.h>
#include <IUnityProfiler.h>
#include <IUnityProfilerCallbacks.h>

#include <atomic>
#include <cstdint>
#include <cstring>
#include <ctime>
#include <sys/syscall.h>
#include <unistd.h>

namespace {

constexpr uint32_t kMaxEvents = 65536;
constexpr int kMaxStackDepth = 32;
constexpr int kMarkerNameMax = 96;

struct PathAEvent {
    int64_t frame;
    int64_t timestampNs;
    uint64_t threadId;
    int64_t bytes;
    int32_t inTarget;
    char topMarker[kMarkerNameMax];
};

static IUnityProfilerCallbacksV2* g_callbacks = nullptr;
static std::atomic<int32_t> g_loaded{0};
static std::atomic<int32_t> g_capturing{0};
static std::atomic<int64_t> g_frameIndex{0};
static std::atomic<uint32_t> g_eventCount{0};
static std::atomic<uint32_t> g_overflowCount{0};
static PathAEvent g_events[kMaxEvents];

struct ThreadMarkerStack {
    const char* names[kMaxStackDepth];
    bool isTarget[kMaxStackDepth];
    int depth = 0;
    int targetDepth = 0;
};

static thread_local ThreadMarkerStack t_stack;

inline int64_t GetMonotonicNs() {
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return static_cast<int64_t>(ts.tv_sec) * 1000000000LL + static_cast<int64_t>(ts.tv_nsec);
}

inline uint64_t GetCurrentTid() {
    return static_cast<uint64_t>(syscall(SYS_gettid));
}

inline bool IsTargetMarkerName(const char* name) {
    if (!name) return false;
    if (std::strcmp(name, "Crowd.BackgroundProbe") == 0) return false;
    return std::strncmp(name, "Crowd.", 6) == 0 || std::strncmp(name, "HpaStar.", 8) == 0;
}

inline bool IsTrackedScopeMarker(const char* name) {
    if (!name) return false;
    if (std::strncmp(name, "Crowd.", 6) == 0 || std::strncmp(name, "HpaStar.", 8) == 0) return true;
    return std::strcmp(name, "Profiler.CollectMethodsMetadata") == 0 ||
           std::strcmp(name, "Application.Tick") == 0 ||
           std::strcmp(name, "Application.TickSceneTracker") == 0 ||
           std::strcmp(name, "PlayerLoop") == 0 ||
           std::strcmp(name, "UpdatePostFrame") == 0 ||
           std::strcmp(name, "CoroutinesDelayedCalls") == 0;
}

static void UNITY_INTERFACE_API OnFrameCallback(void*) {
    g_frameIndex.fetch_add(1, std::memory_order_release);
}

static void UNITY_INTERFACE_API OnScopeMarkerEvent(
    const UnityProfilerMarkerDesc* markerDesc,
    UnityProfilerMarkerEventType eventType,
    uint16_t,
    const UnityProfilerMarkerData*,
    void*) {
    if (!markerDesc || !markerDesc->name) return;
    const bool target = IsTargetMarkerName(markerDesc->name);
    if (eventType == kUnityProfilerMarkerEventTypeBegin) {
        if (t_stack.depth < kMaxStackDepth) {
            t_stack.names[t_stack.depth] = markerDesc->name;
            t_stack.isTarget[t_stack.depth] = target;
            t_stack.depth++;
            if (target) t_stack.targetDepth++;
        }
    } else if (eventType == kUnityProfilerMarkerEventTypeEnd) {
        if (t_stack.depth > 0) {
            t_stack.depth--;
            if (t_stack.isTarget[t_stack.depth] && t_stack.targetDepth > 0) {
                t_stack.targetDepth--;
            }
        }
    }
}

static int64_t ExtractAllocBytes(uint16_t count, const UnityProfilerMarkerData* data) {
    if (count == 0 || !data || !data[0].ptr) return 0;
    switch (data[0].type) {
        case kUnityProfilerMarkerDataTypeInt64:
            return *reinterpret_cast<const int64_t*>(data[0].ptr);
        case kUnityProfilerMarkerDataTypeUInt64:
            return static_cast<int64_t>(*reinterpret_cast<const uint64_t*>(data[0].ptr));
        case kUnityProfilerMarkerDataTypeInt32:
            return static_cast<int64_t>(*reinterpret_cast<const int32_t*>(data[0].ptr));
        case kUnityProfilerMarkerDataTypeUInt32:
            return static_cast<int64_t>(*reinterpret_cast<const uint32_t*>(data[0].ptr));
        default:
            return 0;
    }
}

static void UNITY_INTERFACE_API OnGcAllocEvent(
    const UnityProfilerMarkerDesc*,
    UnityProfilerMarkerEventType eventType,
    uint16_t eventDataCount,
    const UnityProfilerMarkerData* eventData,
    void*) {
    if (eventType != kUnityProfilerMarkerEventTypeBegin) return;
    if (g_capturing.load(std::memory_order_acquire) == 0) return;

    const uint32_t idx = g_eventCount.fetch_add(1, std::memory_order_acq_rel);
    if (idx >= kMaxEvents) {
        g_overflowCount.fetch_add(1, std::memory_order_relaxed);
        return;
    }

    PathAEvent& ev = g_events[idx];
    ev.frame = g_frameIndex.load(std::memory_order_acquire);
    ev.timestampNs = GetMonotonicNs();
    ev.threadId = GetCurrentTid();
    ev.bytes = ExtractAllocBytes(eventDataCount, eventData);
    ev.inTarget = t_stack.targetDepth > 0 ? 1 : 0;

    if (t_stack.depth > 0 && t_stack.names[t_stack.depth - 1]) {
        std::strncpy(ev.topMarker, t_stack.names[t_stack.depth - 1], kMarkerNameMax - 1);
        ev.topMarker[kMarkerNameMax - 1] = '\0';
    } else {
        ev.topMarker[0] = '\0';
    }
}

static void UNITY_INTERFACE_API OnCreateMarkerCallback(
    const UnityProfilerMarkerDesc* markerDesc,
    void*) {
    if (!g_callbacks || !markerDesc || !markerDesc->name) return;
    if (std::strcmp(markerDesc->name, "GC.Alloc") == 0) {
        g_callbacks->RegisterMarkerEventCallback(markerDesc, &OnGcAllocEvent, nullptr);
    } else if (IsTrackedScopeMarker(markerDesc->name)) {
        g_callbacks->RegisterMarkerEventCallback(markerDesc, &OnScopeMarkerEvent, nullptr);
    }
}

}  // namespace

extern "C" {

void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* unityInterfaces) {
    if (!unityInterfaces) return;
    g_callbacks = unityInterfaces->Get<IUnityProfilerCallbacksV2>();
    if (!g_callbacks) return;
    g_callbacks->RegisterFrameCallback(&OnFrameCallback, nullptr);
    g_callbacks->RegisterCreateMarkerCallback(&OnCreateMarkerCallback, nullptr);
    g_loaded.store(1, std::memory_order_release);
}

void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload() {
    g_capturing.store(0, std::memory_order_release);
    if (g_callbacks) {
        g_callbacks->UnregisterCreateMarkerCallback(&OnCreateMarkerCallback, nullptr);
        g_callbacks->UnregisterMarkerEventCallback(nullptr, &OnGcAllocEvent, nullptr);
        g_callbacks->UnregisterMarkerEventCallback(nullptr, &OnScopeMarkerEvent, nullptr);
        g_callbacks->UnregisterFrameCallback(&OnFrameCallback, nullptr);
        g_callbacks = nullptr;
    }
    g_loaded.store(0, std::memory_order_release);
}

int32_t UNITY_INTERFACE_EXPORT CrowdPathA_IsLoaded() {
    return g_loaded.load(std::memory_order_acquire);
}

int64_t UNITY_INTERFACE_EXPORT CrowdPathA_GetFrameIndex() {
    return g_frameIndex.load(std::memory_order_acquire);
}

void UNITY_INTERFACE_EXPORT CrowdPathA_StartCapture() {
    g_capturing.store(0, std::memory_order_release);
    g_eventCount.store(0, std::memory_order_release);
    g_overflowCount.store(0, std::memory_order_release);
    g_capturing.store(1, std::memory_order_release);
}

void UNITY_INTERFACE_EXPORT CrowdPathA_StopCapture() {
    g_capturing.store(0, std::memory_order_release);
}

int32_t UNITY_INTERFACE_EXPORT CrowdPathA_GetEventCount() {
    const uint32_t c = g_eventCount.load(std::memory_order_acquire);
    return static_cast<int32_t>(c < kMaxEvents ? c : kMaxEvents);
}

int32_t UNITY_INTERFACE_EXPORT CrowdPathA_GetOverflowCount() {
    return static_cast<int32_t>(g_overflowCount.load(std::memory_order_acquire));
}

int32_t UNITY_INTERFACE_EXPORT CrowdPathA_GetEvent(
    int32_t index,
    int64_t* frame,
    int64_t* timestampNs,
    uint64_t* threadId,
    int64_t* bytes,
    int32_t* inTarget,
    uint8_t* markerBuf,
    int32_t markerBufLen) {
    const int32_t count = CrowdPathA_GetEventCount();
    if (index < 0 || index >= count) return 0;
    const PathAEvent& ev = g_events[index];
    if (frame) *frame = ev.frame;
    if (timestampNs) *timestampNs = ev.timestampNs;
    if (threadId) *threadId = ev.threadId;
    if (bytes) *bytes = ev.bytes;
    if (inTarget) *inTarget = ev.inTarget;
    if (markerBuf && markerBufLen > 0) {
        const size_t n = std::strlen(ev.topMarker);
        const size_t copyLen = n < static_cast<size_t>(markerBufLen - 1) ? n : static_cast<size_t>(markerBufLen - 1);
        std::memcpy(markerBuf, ev.topMarker, copyLen);
        markerBuf[copyLen] = 0;
    }
    return 1;
}

}  // extern "C"
