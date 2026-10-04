# NOVA VPN — public release channel

The NOVA VPN source repository stays private.

## Public update repository

Create this public repository:

sokolovalex025-cmd/NovaVpn-Releases

Only Windows x64 installers and GitHub Releases should be published there.

## One-time setup

1. Create the public repository `NovaVpn-Releases`.
2. Create a GitHub fine-grained personal access token limited to that repository.
3. Grant only `Contents: Read and write`.
4. In the private `NovaVpn` repository open:
   Settings -> Secrets and variables -> Actions -> New repository secret.
5. Secret name: `RELEASES_TOKEN`.
6. Save the token.

After that, a commit containing `[release]` builds the installer and publishes the release to the public update repository.

The installed NOVA client checks the latest public release, downloads the installer, verifies its SHA-256 digest and only then starts the installer as administrator.
