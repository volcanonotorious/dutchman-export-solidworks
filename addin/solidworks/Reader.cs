using System;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace Dutchman.Export.Sw
{
    /// <summary>The one way in for the button and for the batch program: any document that can be exported.</summary>
    public static class Reader
    {
        /// <summary>The kinds of documents that can be exported.</summary>
        public static readonly int[] Types = { (int)swDocumentTypes_e.swDocPART, (int)swDocumentTypes_e.swDocASSEMBLY };

        public static bool Reads(int documentType) { return Array.IndexOf(Types, documentType) >= 0; }

        public static JObj Read(ISldWorks app, IModelDoc2 doc, out ExportContext context)
        {
            if (doc.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY)
            {
                AssemblyReader assembly = new AssemblyReader(app, doc);
                context = assembly.Context;
                return assembly.Read();
            }
            PartReader reader = new PartReader(app, doc);
            context = reader.Context;
            return reader.Read();
        }
    }
}
