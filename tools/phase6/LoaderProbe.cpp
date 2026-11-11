// LoaderProbe â€” runtime self-test for Client.Library.dll (FunSro.Loader.Library).
//
// It loads the native loader into a 32-bit process, feeds it the same payload that
// FunSro.Core/Components/ClientManager.cs writes to %TEMP%\FunSro_<pid>.tmp, and checks
// that the Detours hooks are actually installed:
//
//   1. CreateMutexA("Silkroad Online Launcher") gets a randomized name (multiclient).
//   2. connect() to the real gateway port is redirected to the local proxy port.
//   3. bind() to the real gateway port is suppressed.
//
// With --no-payload it checks the opposite: without a payload the DLL stays inert
// (the mutex is NOT renamed).
//
// Build (x86): cl /nologo /EHsc /W4 /MT /D_CRT_SECURE_NO_WARNINGS LoaderProbe.cpp /link ws2_32.lib
// Run:         LoaderProbe.exe <path-to-Client.Library.dll> [--no-payload]

#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>

#include <cstdio>
#include <cstring>
#include <fstream>
#include <string>

#pragma comment(lib, "ws2_32.lib")

namespace
{
constexpr unsigned short kProxyPort = 34567;
constexpr unsigned short kGatewayPort = 15779;
constexpr const char* kMutexName = "Silkroad Client";

int g_failures = 0;
int g_checks = 0;

void Check(bool ok, const char* name)
{
    ++g_checks;
    if (!ok)
        ++g_failures;

    std::printf("%s  %s\n", ok ? "PASS" : "FAIL", name);
}

std::string TemporaryPayloadPath()
{
    char directory[MAX_PATH] = { 0 };

    if (GetTempPathA(MAX_PATH, directory) == 0)
        return std::string();

    char name[64] = { 0 };
    _snprintf_s(name, sizeof(name), _TRUNCATE, "FunSro_%lu.tmp", GetCurrentProcessId());

    std::string path(directory);
    if (!path.empty() && path.back() != '\\')
        path += '\\';

    return path + name;
}

// Matches PayloadHelper.h / PayloadWrite<T> in Library.cpp:
//   bool            1 byte
//   string          int32 length + ASCII bytes
//   WORD            2 bytes
//   DWORD           int32 count, then count strings
//   WORD            gateway port
bool WritePayload(const std::string& path)
{
    std::ofstream stream(path, std::ios::binary | std::ios::trunc);
    if (!stream.is_open())
        return false;

    const unsigned char debugMode = 0;
    const char* redirectIp = "127.0.0.1";
    const int redirectLength = static_cast<int>(std::strlen(redirectIp));
    const unsigned short redirectPort = kProxyPort;
    const int gatewayCount = 1;
    const unsigned short gatewayPort = kGatewayPort;

    stream.write(reinterpret_cast<const char*>(&debugMode), sizeof(debugMode));
    stream.write(reinterpret_cast<const char*>(&redirectLength), sizeof(redirectLength));
    stream.write(redirectIp, redirectLength);
    stream.write(reinterpret_cast<const char*>(&redirectPort), sizeof(redirectPort));
    stream.write(reinterpret_cast<const char*>(&gatewayCount), sizeof(gatewayCount));
    stream.write(reinterpret_cast<const char*>(&redirectLength), sizeof(redirectLength));
    stream.write(redirectIp, redirectLength);
    stream.write(reinterpret_cast<const char*>(&gatewayPort), sizeof(gatewayPort));

    return stream.good();
}

bool TryConnect(unsigned short port, int timeoutMs)
{
    SOCKET socketHandle = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (socketHandle == INVALID_SOCKET)
        return false;

    u_long nonBlocking = 1;
    ioctlsocket(socketHandle, FIONBIO, &nonBlocking);

    sockaddr_in address = { 0 };
    address.sin_family = AF_INET;
    address.sin_port = htons(port);
    InetPtonA(AF_INET, "127.0.0.1", &address.sin_addr);

    bool connected = false;
    const int result = connect(socketHandle, reinterpret_cast<sockaddr*>(&address), sizeof(address));

    if (result == 0)
    {
        connected = true;
    }
    else if (WSAGetLastError() == WSAEWOULDBLOCK)
    {
        fd_set writeSet;
        fd_set errorSet;
        FD_ZERO(&writeSet);
        FD_ZERO(&errorSet);
        FD_SET(socketHandle, &writeSet);
        FD_SET(socketHandle, &errorSet);

        timeval timeout = { timeoutMs / 1000, (timeoutMs % 1000) * 1000 };

        if (select(0, nullptr, &writeSet, &errorSet, &timeout) > 0 && FD_ISSET(socketHandle, &writeSet))
        {
            int socketError = 0;
            int length = sizeof(socketError);

            if (getsockopt(socketHandle, SOL_SOCKET, SO_ERROR, reinterpret_cast<char*>(&socketError), &length) == 0)
                connected = socketError == 0;
        }
    }

    closesocket(socketHandle);

    return connected;
}

struct ListenerContext
{
    SOCKET Listener;
    HANDLE Accepted;
};

DWORD WINAPI AcceptThread(LPVOID parameter)
{
    auto* context = static_cast<ListenerContext*>(parameter);
    SOCKET client = accept(context->Listener, nullptr, nullptr);

    if (client != INVALID_SOCKET)
    {
        SetEvent(context->Accepted);
        closesocket(client);
    }

    return 0;
}
} // namespace

int main(int argc, char* argv[])
{
    if (argc < 2)
    {
        std::printf("usage: LoaderProbe.exe <Client.Library.dll> [--no-payload]\n");
        return 2;
    }

    const char* libraryPath = argv[1];
    const bool usePayload = !(argc > 2 && std::strcmp(argv[2], "--no-payload") == 0);

    WSADATA winsockData = { 0 };
    if (WSAStartup(MAKEWORD(2, 2), &winsockData) != 0)
    {
        std::printf("FAIL  WSAStartup\n");
        return 2;
    }

    // A stale listener or service on the gateway port would invalidate the redirect test.
    if (usePayload && TryConnect(kGatewayPort, 500))
    {
        std::printf("SKIP  something already listens on 127.0.0.1:%u\n", kGatewayPort);
        WSACleanup();
        return 3;
    }

    std::string payloadPath;
    if (usePayload)
    {
        payloadPath = TemporaryPayloadPath();
        if (payloadPath.empty() || !WritePayload(payloadPath))
        {
            std::printf("FAIL  write payload\n");
            WSACleanup();
            return 2;
        }

        std::printf("INFO  payload: %s\n", payloadPath.c_str());
    }

    HMODULE library = LoadLibraryA(libraryPath);
    if (library == nullptr)
    {
        std::printf("FAIL  LoadLibraryA(%s) error=%lu\n", libraryPath, GetLastError());
        if (!payloadPath.empty())
            DeleteFileA(payloadPath.c_str());
        WSACleanup();
        return 2;
    }

    // DllMain starts a worker thread; give it time to read the payload and install Detours.
    Sleep(usePayload ? 1500 : 300);

    SetLastError(0);
    HANDLE firstMutex = CreateMutexA(nullptr, FALSE, kMutexName);
    SetLastError(0);
    HANDLE secondMutex = CreateMutexA(nullptr, FALSE, kMutexName);
    const DWORD mutexError = GetLastError();

    if (usePayload)
        Check(firstMutex != nullptr && secondMutex != nullptr && mutexError != ERROR_ALREADY_EXISTS,
              "CreateMutexA renamed (multiclient hook active)");
    else
        Check(firstMutex != nullptr && secondMutex != nullptr && mutexError == ERROR_ALREADY_EXISTS,
              "CreateMutexA not renamed without payload (loader inert)");

    if (firstMutex != nullptr)
        CloseHandle(firstMutex);
    if (secondMutex != nullptr)
        CloseHandle(secondMutex);

    if (usePayload)
    {
        // The loader also renames semaphores whose name contains "Silkroad Client".
        SetLastError(0);
        HANDLE firstSemaphore = CreateSemaphoreA(nullptr, 1, 1, "Silkroad Client Semaphore");
        SetLastError(0);
        HANDLE secondSemaphore = CreateSemaphoreA(nullptr, 1, 1, "Silkroad Client Semaphore");
        const DWORD semaphoreError = GetLastError();

        Check(firstSemaphore != nullptr && secondSemaphore != nullptr && semaphoreError != ERROR_ALREADY_EXISTS,
              "CreateSemaphoreA renamed (multiclient hook active)");

        if (firstSemaphore != nullptr)
            CloseHandle(firstSemaphore);
        if (secondSemaphore != nullptr)
            CloseHandle(secondSemaphore);

        SOCKET listener = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        sockaddr_in listenAddress = { 0 };
        listenAddress.sin_family = AF_INET;
        listenAddress.sin_port = htons(kProxyPort);
        InetPtonA(AF_INET, "127.0.0.1", &listenAddress.sin_addr);

        bool listening = listener != INVALID_SOCKET
            && bind(listener, reinterpret_cast<sockaddr*>(&listenAddress), sizeof(listenAddress)) == 0
            && listen(listener, 1) == 0;

        Check(listening, "proxy listener started on 127.0.0.1:34567");

        ListenerContext context = { listener, CreateEventA(nullptr, TRUE, FALSE, nullptr) };
        HANDLE acceptThread = listening ? CreateThread(nullptr, 0, AcceptThread, &context, 0, nullptr) : nullptr;

        // connect() must be rewritten from 15779 to 34567 by the Detours hook.
        Check(TryConnect(kGatewayPort, 2000), "connect() to 15779 redirected (Detours hook active)");

        if (acceptThread != nullptr)
        {
            Check(WaitForSingleObject(context.Accepted, 2000) == WAIT_OBJECT_0,
                  "proxy listener accepted the redirected connection");
            WaitForSingleObject(acceptThread, 1000);
            CloseHandle(acceptThread);
        }

        if (context.Accepted != nullptr)
            CloseHandle(context.Accepted);

        // bind() to the real gateway port is suppressed (returns success without binding).
        SOCKET firstBind = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        SOCKET secondBind = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
        sockaddr_in bindAddress = { 0 };
        bindAddress.sin_family = AF_INET;
        bindAddress.sin_port = htons(kGatewayPort);
        bindAddress.sin_addr.s_addr = INADDR_ANY;

        const int firstBindResult = bind(firstBind, reinterpret_cast<sockaddr*>(&bindAddress), sizeof(bindAddress));
        const int secondBindResult = bind(secondBind, reinterpret_cast<sockaddr*>(&bindAddress), sizeof(bindAddress));

        Check(firstBindResult == 0 && secondBindResult == 0, "bind() to 15779 suppressed (both binds succeed)");

        closesocket(firstBind);
        closesocket(secondBind);

        if (listener != INVALID_SOCKET)
            closesocket(listener);
    }

    std::printf("RESULT  %d/%d checks passed\n", g_checks - g_failures, g_checks);

    if (!payloadPath.empty())
        DeleteFileA(payloadPath.c_str());

    // Do not FreeLibrary: the Detours hooks would point into unmapped code.
    WSACleanup();

    return g_failures == 0 ? 0 : 1;
}

