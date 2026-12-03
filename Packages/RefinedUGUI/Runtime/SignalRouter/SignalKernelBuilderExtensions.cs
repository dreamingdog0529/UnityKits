#if REFINEDUGUI_SUPPORT_SIGNALROUTER
using System;
using UnityKits.SignalRouter;

namespace UnityKits.RefinedUGUI.SignalRouter
{
    public static class SignalKernelBuilderExtensions
    {
        public static SignalKernelBuilder AddRefinedUguiState(this SignalKernelBuilder builder, string documentId = SignalRouterBinder.DefaultStateDocumentId)
        {
            if (builder == null)
                throw new ArgumentNullException(nameof(builder));

            return builder.AddStateDocument(documentId, document => document.AddString("controls").AddInt32("controlCount"));
        }
    }
}
#endif
