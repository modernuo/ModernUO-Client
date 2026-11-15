// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Assets;
using MUOC.IO;
using System;
using System.Threading.Tasks;

namespace MUOC.Assets
{
    public abstract class UOFileLoader : IDisposable
    {
        protected UOFileLoader(UOFileManager fileManager)
        {
            FileManager = fileManager;
        }

        public UOFileManager FileManager { get; }

        public bool IsDisposed { get; private set; }

        public virtual void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            IsDisposed = true;

            ClearResources();
        }


        public abstract void Load();

        public virtual void ClearResources()
        {
        }
    }
}