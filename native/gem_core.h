#pragma once
#include <stdint.h>

#ifdef GEM_BUILD
#define GEM_API __declspec(dllexport)
#else
#define GEM_API __declspec(dllimport)
#endif
#ifdef __cplusplus
extern "C" {
#endif

typedef struct GemBatch GemBatch;
typedef struct GemStore GemStore;
typedef struct GemView GemView;
typedef struct GemBytes { const char* data; uint32_t size; } GemBytes;
// Synchronous host resolver. Bytes remain readable through the next call.
// Return GEM_OK for an existing file, GEM_PASS if absent, negative on I/O failure.
typedef int (*GemResolve)(void* context, const char* path, GemBytes* out);
enum GemStatus {
    GEM_OK = 0, GEM_PASS = 1, GEM_UNSUPPORTED = 2,
    GEM_INVALID = -1, GEM_LIMIT = -2, GEM_DUPLICATE = -3, GEM_FAILED = -4,
    GEM_SUPERSEDED = -5
};
GEM_API uint32_t gem_abi(void);
GEM_API GemStore* gem_create(void);
GEM_API void gem_destroy(GemStore* store);
GEM_API GemBatch* gem_begin(void);
GEM_API void gem_discard(GemBatch* batch);
// Pass only validated final SDL produced by the host's merge engine.
GEM_API int gem_put(GemBatch* batch, const char* path, GemBytes script);
// Native subset: complete declarative documents, low to high. NULL stock = new file.
GEM_API int gem_merge(GemBatch* batch, const char* path, const GemBytes* stock,
                      const GemBytes* layers, uint32_t count);
// Compare staged bytes before publishing. The pointer expires on the next batch operation.
GEM_API int gem_preview(const GemBatch* batch, const char* path, GemBytes* out);
// Publish consumes the batch on success only. An empty batch clears all overrides.
GEM_API int gem_publish(GemStore* store, GemBatch* batch);
GEM_API GemView* gem_acquire(GemStore* store);
GEM_API uint64_t gem_generation(const GemView* view);
GEM_API uint32_t gem_count(const GemView* view);
// Borrowed bytes stay valid until gem_release(view), even after another publish.
GEM_API int gem_lookup(const GemView* view, const char* path, GemBytes* out);
GEM_API void gem_release(GemView* view);
// Diagnostic only: 1 competing fields/atomic blocks, 2 whole-path fallback, 0 otherwise.
GEM_API int gem_decision(const GemView* view, const char* path);
// Bounded UTF-8 list of conflicting macro sites, borrowed for this view's lifetime.
GEM_API int gem_macro_notes(const GemView* view, const char* path, GemBytes* out);
GEM_API int gem_extension_sources(const GemView* view, const char* path, uint32_t* ids, uint32_t capacity);
// The host matches normalized paths/globs or verbatim "regex:..." selectors
// only against its own installed mission index (also for native fallbacks).
typedef int (*GemMissionRule)(void*, uint32_t, const char*, const char*);
GEM_API int gem_mission_rules(const GemView* view, GemMissionRule visit, void* context);
GEM_API int gem_error_text(GemStore* store, char* out, uint32_t capacity);
// Emit one validated {patch ...} declaration. PASS = equivalent; UNSUPPORTED = keep native.
GEM_API int gem_export_patch(const char* key, GemBytes original, GemBytes mod, char* out, uint32_t capacity);
// Same validation, but the filename supplies the target in extensions/<key>.gem.
GEM_API int gem_export_rule(const char* key, GemBytes original, GemBytes mod, char* out, uint32_t capacity);
GEM_API int gem_compare_script(GemBytes a, GemBytes b);

// Runtime Apply: one immutable raw VFS listing per enabled mod, low to high.
// Read layer 0 = stock; layers 1..count are indexed in this Apply only.
// As for GemResolve, keep bytes valid until the next callback. No overlay reads.
typedef struct GemLayer { const char* const* paths; uint32_t count; } GemLayer;
typedef int (*GemReadLayer)(void* context, uint32_t layer, const char* path, GemBytes* out);
typedef struct GemReport { uint32_t conflicts, fallback, includes, outputs; } GemReport;
enum GemMode { GEM_NATIVE_ONLY = 0, GEM_OFFLINE_SHARED_VIEW = 1 };
// Unique increasing revision, including for a reload of the same list. Use a
// dedicated store. Unknown mode = native only. A failed revision has no view.
GEM_API int gem_reapply(GemStore* store, uint64_t revision, uint32_t mode,
                        const GemLayer* layers, uint32_t count, GemReadLayer read,
                        void* context, GemReport* report);
// Declarative conditions: catalog, raw resources, or the owning layer's options.
// "config" uses id + LF + operator + LF + expected value (UTF-8).
// query returns 1 for present, 0 for absent, negative on failure. UTF-8 argument.
typedef int (*GemQuery)(void*, uint32_t layer, const char* kind, GemBytes argument);
GEM_API int gem_reapply_with_query(GemStore* store, uint64_t revision, uint32_t mode,
                        const GemLayer* layers, uint32_t count, GemReadLayer read,
                        void* context, GemReport* report, GemQuery query);
// Exact resource paths reserved for native priority. Keep the originals mounted
// for include resolution, but never write generated replacements for these paths.
GEM_API int gem_reapply_with_policy(GemStore* store, uint64_t revision, uint32_t mode,
                        const GemLayer* layers, uint32_t count, GemReadLayer read,
                        void* context, GemReport* report, GemQuery query, GemLayer overrides);
// Expand a manifest selector against stock and raw files through layer, plus
// earlier create declarations. For copiesOnly, match just this layer's raw files.
// Return resource-relative keys valid until the next expansion callback.
typedef int (*GemExpand)(void*,uint32_t layer,const char* selector,int copiesOnly,
                         GemLayer created,GemLayer* result);
GEM_API int gem_reapply_with_patterns(GemStore* store, uint64_t revision, uint32_t mode,
                        const GemLayer* layers, uint32_t count, GemReadLayer read,
                        void* context, GemReport* report, GemQuery query, GemLayer overrides, GemExpand expand);
GEM_API int gem_when_counts(const GemView* view, uint32_t layer, uint32_t* matched, uint32_t* skipped);
// Exact ignored local copies and mission patterns, in resource-relative form.
typedef int (*GemFallbackFile)(void*,uint32_t,const char*);
GEM_API int gem_native_fallbacks(const GemView* view,GemFallbackFile visit,void* context);
GEM_API GemView* gem_acquire_for(GemStore* store, uint64_t revision);
typedef int (*GemVisit)(void* context, const char* path, GemBytes data);
GEM_API int gem_visit(const GemView* view, GemVisit visit, void* context);
// Dedicated output layer only (NOT the raw mods). Count paths not yet mounted
// and stale paths that would shadow native resources. No writes or callbacks.
typedef struct GemCoverage { uint32_t missing, stale; } GemCoverage;
// GEM_OK: same path set. GEM_UNSUPPORTED: remount the entire output layer.
GEM_API int gem_check_mount(const GemView* view, const GemLayer* mounted, GemCoverage* result);

// Script-only consumer API. Keep the same view and immutable native source for
// the entire operation. On a native hit the resolver owns the bytes; consume
// before the next resolver call. The resolver MUST NOT call this API recursively.
GEM_API int gem_read_script(const GemView* view, const char* path, GemResolve native_read,
                            void* context, GemBytes* out);
// Direct child files only. Input and output are full virtual paths, not basenames.
// Preserve native order, replace in place and append new paths in canonical order.
// Callback strings are valid only during that callback. No disk access.
typedef int (*GemListScript)(void* context, const char* path, uint32_t overridden);
GEM_API int gem_list_scripts(const GemView* view, const char* directory, const GemLayer* native_files,
                             GemListScript emit, void* context);
// Diagnostic readback through an independent final reader, not a network check.
typedef struct GemReadback { uint32_t matched, missing, different; } GemReadback;
GEM_API int gem_verify_scripts(const GemView* view, GemResolve final_read, void* context,
                               GemReadback* result);

#ifdef __cplusplus
}
#endif
