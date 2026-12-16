// Thin JNI bridge from Kotlin to Verovio's C API. It holds no music logic.
#include "c_wrapper.h"
#include <jni.h>
#include <string>

namespace {

std::string str(JNIEnv *env, jstring s) {
    if (s == nullptr) return {};
    const char *c = env->GetStringUTFChars(s, nullptr);
    if (c == nullptr) return {}; // out of memory; the pending OutOfMemoryError surfaces on return to Kotlin
    std::string out(c);
    env->ReleaseStringUTFChars(s, c);
    return out;
}

// JNI forbids most calls, NewStringUTF among them, while an exception is pending: the result is then null and the
// pending exception (an OutOfMemoryError from str) is what Kotlin sees.
jstring jstr(JNIEnv *env, const char *c) {
    if (env->ExceptionCheck()) return nullptr;
    return env->NewStringUTF(c != nullptr ? c : "");
}

// Whether a string argument could not be read; the toolkit is then not called with an empty one.
bool failed(JNIEnv *env) {
    return env->ExceptionCheck() == JNI_TRUE;
}

void *tk(jlong ptr) {
    return reinterpret_cast<void *>(ptr);
}

} // namespace

#define VRV_JNI(ret, name)                                                                                             \
    extern "C" JNIEXPORT ret JNICALL Java_io_github_lingshf_pianocoach_score_VerovioToolkit_##name

VRV_JNI(jlong, nativeCreate)(JNIEnv *env, jclass, jstring resourcePath) {
    enableLog(false);
    std::string path = str(env, resourcePath);
    if (failed(env)) return 0;
    return reinterpret_cast<jlong>(vrvToolkit_constructorResourcePath(path.c_str()));
}

VRV_JNI(void, nativeDestroy)(JNIEnv *, jclass, jlong ptr) {
    vrvToolkit_destructor(tk(ptr));
}

VRV_JNI(jstring, nativeVersion)(JNIEnv *env, jclass, jlong ptr) {
    return jstr(env, vrvToolkit_getVersion(tk(ptr)));
}

VRV_JNI(jboolean, nativeSetOptions)(JNIEnv *env, jclass, jlong ptr, jstring json) {
    std::string options = str(env, json);
    if (failed(env)) return JNI_FALSE;
    return vrvToolkit_setOptions(tk(ptr), options.c_str());
}

VRV_JNI(jboolean, nativeLoadData)(JNIEnv *env, jclass, jlong ptr, jstring data) {
    std::string input = str(env, data);
    if (failed(env)) return JNI_FALSE;
    return vrvToolkit_loadData(tk(ptr), input.c_str());
}

VRV_JNI(void, nativeRedoLayout)(JNIEnv *env, jclass, jlong ptr, jstring json) {
    std::string options = str(env, json);
    if (failed(env)) return;
    vrvToolkit_redoLayout(tk(ptr), options.c_str());
}

VRV_JNI(jint, nativePageCount)(JNIEnv *, jclass, jlong ptr) {
    return vrvToolkit_getPageCount(tk(ptr));
}

VRV_JNI(jstring, nativeRenderToSvg)(JNIEnv *env, jclass, jlong ptr, jint page) {
    return jstr(env, vrvToolkit_renderToSVG(tk(ptr), page, false));
}

VRV_JNI(jstring, nativeRenderToTimemap)(JNIEnv *env, jclass, jlong ptr, jstring json) {
    std::string options = str(env, json);
    if (failed(env)) return nullptr;
    return jstr(env, vrvToolkit_renderToTimemap(tk(ptr), options.c_str()));
}

VRV_JNI(jstring, nativeGetMei)(JNIEnv *env, jclass, jlong ptr, jstring json) {
    std::string options = str(env, json);
    if (failed(env)) return nullptr;
    return jstr(env, vrvToolkit_getMEI(tk(ptr), options.c_str()));
}

VRV_JNI(jstring, nativeGetMidiValues)(JNIEnv *env, jclass, jlong ptr, jstring id) {
    std::string element = str(env, id);
    if (failed(env)) return nullptr;
    return jstr(env, vrvToolkit_getMIDIValuesForElement(tk(ptr), element.c_str()));
}

VRV_JNI(jint, nativePageWithElement)(JNIEnv *env, jclass, jlong ptr, jstring id) {
    std::string element = str(env, id);
    if (failed(env)) return 0;
    return vrvToolkit_getPageWithElement(tk(ptr), element.c_str());
}
