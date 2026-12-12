#include <windows.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.ApplicationModel.Background.h>
#include <winrt/Windows.ApplicationModel.h>
#include <winrt/Windows.Graphics.Printing.Workflow.h>
#include <winrt/Windows.Graphics.Printing.PrintSupport.h>
#include <winrt/Windows.Storage.Streams.h>
#include <winrt/Windows.Storage.h>

using namespace winrt;
using namespace Windows::Foundation;
using namespace Windows::ApplicationModel;
using namespace Windows::ApplicationModel::Background;
using namespace Windows::Graphics::Printing::Workflow;
using namespace Windows::Graphics::Printing::PrintSupport;
using namespace Windows::Storage;
using namespace Windows::Storage::Streams;

struct PrintTask : implements<PrintTask, IBackgroundTask> {
    PrintWorkflowVirtualPrinterSession session{nullptr};
    BackgroundTaskDeferral lifetime{nullptr};
    void Run(IBackgroundTaskInstance const& task) {
        if (auto trigger = task.TriggerDetails().try_as<PrintSupportExtensionTriggerDetails>()) {
            auto support = trigger.Session();
            auto hold = task.GetDeferral();
            task.Canceled([hold, support](auto const&, auto) { hold.Complete(); });
            support.PrintTicketValidationRequested([](auto const&, auto const& args) {
                auto validation = args.GetDeferral();
                args.SetPrintTicketValidationStatus(WorkflowPrintTicketValidationStatus::Resolved);
                validation.Complete();
            });
            support.Start();
            return;
        }
        session = task.TriggerDetails().as<PrintWorkflowVirtualPrinterTriggerDetails>().VirtualPrinterSession();
        lifetime = task.GetDeferral();
        session.VirtualPrinterDataAvailable({get_strong(), &PrintTask::receive});
        session.Start();
    }
    fire_and_forget receive(PrintWorkflowVirtualPrinterSession, PrintWorkflowVirtualPrinterDataAvailableEventArgs job) {
        auto self = get_strong();
        session = nullptr;
        auto status = PrintWorkflowSubmittedStatus::Failed;
        try {
            auto dir = ApplicationData::Current().LocalFolder();
            GUID id{}; check_hresult(CoCreateGuid(&id)); auto name = to_hstring(guid{id});
            auto file = co_await dir.CreateFileAsync(name + L".part");
            auto output = co_await file.OpenAsync(FileAccessMode::ReadWrite);
            co_await RandomAccessStream::CopyAndCloseAsync(job.SourceContent().GetInputStream(), output.GetOutputStreamAt(0));
            output.Close();
            co_await file.RenameAsync(name + L".oxps");
            co_await FullTrustProcessLauncher::LaunchFullTrustProcessForCurrentAppAsync();
            status = PrintWorkflowSubmittedStatus::Succeeded;
        } catch (...) {
            OutputDebugStringW(to_message().c_str());
        }
        try { job.CompleteJob(status); } catch (...) {}
        lifetime.Complete();
    }
};

struct Factory : implements<Factory, Windows::Foundation::IActivationFactory> {
    Windows::Foundation::IInspectable ActivateInstance() { return make<PrintTask>(); }
};

extern "C" __declspec(dllexport) int32_t __stdcall DllGetActivationFactory(void*, void** result) noexcept {
    try { *result = detach_abi(make<Factory>()); return S_OK; }
    catch (...) { return to_hresult(); }
}


