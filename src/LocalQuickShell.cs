using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Win32;

namespace FFmpegForge
{
    // Per-user Explorer verbs only. Activation selects a preset in a visible
    // dialog; the user still explicitly starts conversion. No headless mode.
    public static class LocalQuickShell
    {
        public const string Activation="--quick-dialog";
        const string Verb="FFmpegForgeLite.Quick";
        const string Owner="FFmpegForgeLite.LocalQuick.v1";
        const string Associations=@"Software\Classes\SystemFileAssociations";
        static readonly string[] Video={"mkv","mp4","m4v","mov","avi","webm","mpg","ts","m2ts"};
        static readonly string[] Audio={"wav","flac","mka","mp3","m4a","aac","ogg","opus","wma","aiff","aif","ac3","eac3","mp2","wv","tta","au","w64","oga"};
        static readonly string[] Image={"png","jpg","jpeg","bmp","webp"};
        public static string[] Extensions{get{return Video.Concat(Audio).Concat(Image).ToArray();}}
        static LocalQuickConvert.Profile[] Profiles(string extension){
            var kind=Video.Contains(extension)?MediaKind.Video:Audio.Contains(extension)?MediaKind.Audio:MediaKind.Image;
            return LocalQuickConvert.Profiles.Where(x=>x.Kind==kind).ToArray();
        }
        public static bool Parse(string[] args,out string path,out string preset){
            path=preset=null;
            if(args==null||args.Length==0||args[0]!=Activation)return false;
            if(args.Length!=3)throw new InvalidOperationException("Invalid local quick dialog activation.");
            var profile=LocalQuickConvert.Find(args[1]);
            if(profile==null)throw new InvalidOperationException("Unknown quick dialog preset.");
            path=AdvancedRecovery.RequireLocalResource(args[2]);
            if(Formats.KindFromExt(path)!=profile.Kind||!Extensions.Contains(Formats.ExtOf(path)))throw new InvalidOperationException("Input does not match the quick dialog preset.");
            preset=profile.Key;return true;
        }
        static string Key(string ext){return "."+ext+@"\shell\"+Verb;}
        static void RequireOwned(RegistryKey parent){
            if(parent==null)return;
            if(!Object.Equals(parent.GetValue("ForgeLiteOwner"),Owner)||parent.GetSubKeyNames().Any(n=>n!="shell"))
                throw new InvalidOperationException("Explorer menu is not owned by Forge Lite.");
            if(parent.GetValueNames().Any(n=>!new[]{"","ForgeLiteOwner","MUIVerb","Icon","SubCommands","MultiSelectModel"}.Contains(n)))throw new InvalidOperationException("Explorer menu has unknown values.");
            using(var children=parent.OpenSubKey("shell")){
                if(children==null)return;
                foreach(string n in children.GetSubKeyNames()){
                    using(var child=children.OpenSubKey(n)){
                        if(!n.StartsWith("ForgeLite.",StringComparison.Ordinal)||!Object.Equals(child.GetValue("ForgeLiteOwner"),Owner)||child.GetSubKeyNames().Any(x=>x!="command")||child.GetValueNames().Any(x=>!new[]{"","ForgeLiteOwner","MUIVerb","MultiSelectModel"}.Contains(x)))
                            throw new InvalidOperationException("Explorer submenu has unknown or unowned content.");
                        using(var cmd=child.OpenSubKey("command"))
                            if(cmd!=null&&(cmd.GetSubKeyNames().Length!=0||cmd.GetValueNames().Any(x=>x!="")))throw new InvalidOperationException("Explorer command contains unknown data.");
                    }
                }
            }
        }
        public static void Install(RegistryKey root,string exe){
            exe=AdvancedRecovery.RequireLocalResource(exe);
            if(exe.IndexOf('%')>=0||!Path.GetExtension(exe).Equals(".exe",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Use a local EXE path without percent signs for Explorer registration.");
            foreach(string ext in Extensions)using(var p=root.OpenSubKey(Key(ext)))RequireOwned(p);
            foreach(string ext in Extensions){
                bool exists;
                using(var existing=root.OpenSubKey(Key(ext))){exists=existing!=null;RequireOwned(existing);}
                if(exists)root.DeleteSubKeyTree(Key(ext),false);
                using(var p=root.CreateSubKey(Key(ext))){
                    p.SetValue("ForgeLiteOwner",Owner);p.SetValue("MUIVerb","FFmpeg Forge Lite — Quick conversion");
                    p.SetValue("Icon","\""+exe+"\",0");p.SetValue("SubCommands","");p.SetValue("MultiSelectModel","Single");
                    using(var children=p.CreateSubKey("shell"))foreach(var profile in Profiles(ext)){
                        using(var child=children.CreateSubKey("ForgeLite."+profile.Key)){
                            child.SetValue("ForgeLiteOwner",Owner);child.SetValue("MUIVerb",profile.Label);child.SetValue("MultiSelectModel","Single");
                            using(var command=child.CreateSubKey("command"))
                                command.SetValue("","\""+exe+"\" "+Activation+" "+profile.Key+" \"%1\"",RegistryValueKind.String);
                        }
                    }
                }
            }
        }
        public static void Remove(RegistryKey root){
            foreach(string ext in Extensions)using(var p=root.OpenSubKey(Key(ext)))RequireOwned(p);
            foreach(string ext in Extensions)root.DeleteSubKeyTree(Key(ext),false);
        }
        public static void InstallCurrentUser(string exe){using(var root=Registry.CurrentUser.CreateSubKey(Associations))Install(root,exe);}
        public static void RemoveCurrentUser(){using(var root=Registry.CurrentUser.OpenSubKey(Associations,true)){if(root!=null)Remove(root);}}
    }
}
