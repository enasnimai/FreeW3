# Name and logo

The source code of FreeW3 is free software under the [GNU GPL v3](LICENSE). You may use, study, change and share it. **The name and the logo are not part of that license.**

"FreeW3", "FreeW3 Browser" and the FW3 logo and icon identify the official version. They are not registered trademarks, but all rights to them are reserved.

## You may
- share exact, unmodified copies of the official installer under its own name
- write about FreeW3, link to it, and say truthfully that your program is "based on FreeW3" or "works with FreeW3"
- use the name and icon while developing or testing changes for this project

## You may not
- distribute a modified version under the name FreeW3, a confusingly similar name, or with its logo or icon
- suggest that your version is official, or is approved or supported by this project
- use the name or logo for a website or account that could be mistaken for the official one

If you distribute a modified version, give it a different name, icon and update address, and say clearly that it was changed.

## Additional terms under section 7 of the GPL
As section 7 of the GNU GPL v3 allows, these terms apply to the material of this project:

- **7(c):** misrepresenting the origin of this material is prohibited, and modified versions must be marked in reasonable ways as different from the original version.
- **7(e):** no rights are granted under trademark law to use the names, logos or icons of this project, except as described above.

These terms do not limit any other right the GPL gives you. Components by others keep their own licenses; see [THIRD-PARTY-LICENSES.txt](THIRD-PARTY-LICENSES.txt).

## Is my copy official?
The only official source is https://github.com/enasnimai/FreeW3. From version 0.21.1 on, GitHub signs a statement for every installer it builds from this repository. With the [GitHub CLI](https://cli.github.com) anyone can check it:

```
gh attestation verify FreeW3-0.27.1-x64.msi --repo enasnimai/FreeW3
```

If this fails, do not install the file. If it succeeds, the file was built from this repository and has not been changed since. It does not mean that the code has been independently reviewed.
