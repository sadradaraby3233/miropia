OpenAL Soft 1.25.2

Upstream release: https://github.com/kcat/openal-soft/releases/tag/1.25.2
Upstream source commit: b2c48f7718ef3fcf67921a8b6534c4914e328970
Binary package SHA-256: 67a0c4b800bd860c93c04f38caf8cbe4875f9c84700ac430efc451f70e265434

The local OpenAL32.dll is the unmodified 64-bit OpenAL Soft implementation
from bin/Win64/soft_oal.dll, renamed as a drop-in OpenAL library. The separate
router in the upstream distribution is not used. OpenAL Soft is distributed
under the GNU Lesser General Public License; see LICENSE-OPENAL.txt. It is
loaded dynamically from beside the Windows executable and may be replaced
by a compatible DLL. Build source for this DLL, including the upstream build
files, is available in third_party/openal-soft/openal-soft-1.25.2.tar.gz in the matching
Miropia release source archive or by retrieving the upstream commit above.
