# Third-party notices

SharpGit2 is distributed under the GNU General Public License, version 2, with the libgit2 Linking Exception (see
[LICENSE](LICENSE)). It contains code from the projects below, which keep their own copyright and license terms.

## libgit2

Copyright (C) the libgit2 contributors. Licensed under the GNU General Public License, version 2, with the Linking
Exception (the terms reproduced in [LICENSE](LICENSE)). The list of contributors is in libgit2's `AUTHORS` file:
<https://github.com/libgit2/libgit2/blob/main/AUTHORS>

Most of `SharpGit2.Managed` and `SharpGit2.Managed.Tests` are modified versions of libgit2's sources and tests,
translated from C to C#. The files were changed by the SharpGit2 authors; the git history of this repository records
what was changed and when.

## LibXDiff

Copyright (C) 2003-2016 Davide Libenzi, Johannes E. Schindelin. Licensed under the GNU Lesser General Public License,
version 2.1 or later ([LICENSES/LGPL-2.1.txt](LICENSES/LGPL-2.1.txt)), as included in libgit2 (`deps/xdiff`).

Used in: `SharpGit2.Managed/Diff/XDiff*.cs`.

## xdiff histogram diff

Used in: the histogram algorithm of `SharpGit2.Managed/Diff/XDiff.cs`.

```
Copyright (C) 2010, Google Inc.
and other copyright owners as documented in JGit's IP log.

This program and the accompanying materials are made available
under the terms of the Eclipse Distribution License v1.0 which
accompanies this distribution, is reproduced below, and is
available at http://www.eclipse.org/org/documents/edl-v10.php

All rights reserved.

Redistribution and use in source and binary forms, with or
without modification, are permitted provided that the following
conditions are met:

- Redistributions of source code must retain the above copyright
  notice, this list of conditions and the following disclaimer.

- Redistributions in binary form must reproduce the above
  copyright notice, this list of conditions and the following
  disclaimer in the documentation and/or other materials provided
  with the distribution.

- Neither the name of the Eclipse Foundation, Inc. nor the
  names of its contributors may be used to endorse or promote
  products derived from this software without specific prior
  written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND
CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES,
INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES
OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR
CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT
NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT,
STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF
ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## reftable

Used in: `SharpGit2.Managed/ReferenceDB/RefTable/`.

```
BSD License

Copyright (c) 2020, Google LLC
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

* Redistributions of source code must retain the above copyright notice,
this list of conditions and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright
notice, this list of conditions and the following disclaimer in the
documentation and/or other materials provided with the distribution.

* Neither the name of Google LLC nor the names of its contributors may
be used to endorse or promote products derived from this software
without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## wildmatch

Written by Rich $alz; modified by Wayne Davison. Released into the public domain.

Used in: `SharpGit2.Managed/WildMatch.cs`.

## Test resources

The repositories and files under `TestingResources` come from libgit2's test suite (`tests/resources`) and are covered
by libgit2's license above. Some of them contain libgit2's own history and the identities of its contributors.
