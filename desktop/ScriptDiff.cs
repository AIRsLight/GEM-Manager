using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using static GEM.Texts;

namespace GEM {
// Row numbers refer to the original documents. Zero is an alignment gap, not an empty source line.
sealed class ScriptDiff {
    public struct Line {
        public int Number, HighlightStart, HighlightEnd;
        public string Code;
        public bool Changed;
    }
    // Store rows in screen order, but describe edits from the right-hand reference to the pinned file.
    public readonly List<Line> Current=new List<Line>(), Reference=new List<Line>();
    public readonly List<int> Changes=new List<int>();
    public int Removed,Added;

    // Guard the alignment data against newline-only inputs
    // with millions of rows, independently of how far apart the edits are.
    const int MaxRows=250000;
    static string[] Lines(byte[] bytes){
        string text=Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        if(text.IndexOf('\0')>=0)throw Failure(msg=>new InvalidOperationException(msg),"不是文本文件","Not a text file");
        if(text.Length==0)return Array.Empty<string>();
        text=text.Replace("\r\n","\n").Replace('\r','\n');
        int count=1;
        foreach(char c in text)if(c=='\n'&&++count>MaxRows)
            throw Failure(msg=>new InvalidOperationException(msg),"单侧超过 25 万行，请分别查看原文。","Over 250,000 lines on one side. View each file separately.");
        return text.Split('\n');
    }

    public bool Grouped{get;private set;}
    public ScriptDiff(byte[] current,byte[] reference,CancellationToken token=default){
        token.ThrowIfCancellationRequested();
        var x=Lines(current);
        var y=ReferenceEquals(current,reference)?x:Lines(reference);
        int l=0,r=0;
        Current.Capacity=Reference.Capacity=Math.Max(x.Length,y.Length);
        void Emit(int endX,int endY){
            if(l==endX&&r==endY)return;
            Changes.Add(Current.Count);
            Added+=endX-l;Removed+=endY-r;
            while(l<endX||r<endY){
                if((Current.Count&1023)==0)token.ThrowIfCancellationRequested();
                var left=new Line{Code=l<endX?x[l]:"",Number=l<endX?l+1:0,Changed=true};
                var right=new Line{Code=r<endY?y[r]:"",Number=r<endY?r+1:0,Changed=true};
                if(l<endX&&r<endY)MarkDifference(ref left,ref right);
                Current.Add(left);Reference.Add(right);
                if(l<endX)l++;
                if(r<endY)r++;
            }
        }
        void Match(int i,int j){
            Emit(i,j);
            Current.Add(new Line{Code=x[l],Number=l+1});Reference.Add(new Line{Code=y[r],Number=r+1});
            l++;r++;
        }
        var matcher=new Matcher(x,y,token,Match);
        Grouped=matcher.Run();
        Emit(x.Length,y.Length);
    }

    // Match unique, ordered script lines first; compare only the gaps. Myers
    // searches from both ends with two reusable frontiers, never a trace matrix.
    sealed class Matcher {
        readonly string[] x,y;
        readonly CancellationToken token;
        readonly Action<int,int> match;
        int[] ahead,behind;
        bool grouped;
        int work=8_000_000; // frontier steps, not a limit on the area between edits
        public Matcher(string[] x,string[] y,CancellationToken token,Action<int,int> match){
            this.x=x;this.y=y;this.token=token;this.match=match;
        }
        public bool Run(){
            Range(0,x.Length,0,y.Length,0);
            return grouped;
        }
        void Range(int a,int b,int c,int d,int depth){
            token.ThrowIfCancellationRequested();
            while(a<b&&c<d&&x[a]==y[c]){
                if((a&1023)==0)token.ThrowIfCancellationRequested();
                match(a++,c++);
            }
            int end=b;
            while(a<b&&c<d&&x[b-1]==y[d-1]){b--;d--;}
            if(a<b&&c<d){
                if(b-a==1||d-c==1){
                    if(b-a==1){
                        int p=Array.IndexOf(y,x[a],c,d-c);
                        if(p>=0)match(a,p);
                    }else{
                        int p=Array.IndexOf(x,y[c],a,b-a);
                        if(p>=0)match(p,c);
                    }
                }else if(depth==0&&Math.Max(b-a,d-c)>512){
                    var anchors=Anchors(a,b,c,d);
                    foreach(var p in anchors){
                        Range(a,p.left,c,p.right,1);
                        match(p.left,p.right);
                        a=p.left+1;c=p.right+1;
                    }
                    Range(a,b,c,d,1);
                }else if(depth<64&&Split(a,b,c,d,out int i,out int j)&&
                    (i>a||j>c)&&(i<b||j<d)){
                    Range(a,i,c,j,depth+1);
                    Range(i,b,j,d,depth+1);
                }else{
                    // Entirely rewritten blocks may be quadratic in time. Keep
                    // both originals and continue with the next ordered anchor.
                    grouped=true;
                }
            }
            for(;b<end;b++,d++)match(b,d);
        }

        List<(int left,int right)> Anchors(int a,int b,int c,int d){
            var positions=new Dictionary<string,(int left,int right)>(StringComparer.Ordinal);
            for(int i=a;i<b;i++){
                if((i&1023)==0)token.ThrowIfCancellationRequested();
                positions[x[i]]=(positions.ContainsKey(x[i])?-1:i,-1);
            }
            for(int j=c;j<d;j++){
                if((j&1023)==0)token.ThrowIfCancellationRequested();
                if(positions.TryGetValue(y[j],out var pos)&&pos.left>=0)
                    positions[y[j]]=(pos.left,pos.right==-1?j:-2);
            }
            // Longest increasing subsequence of the matching line numbers.
            var pairs=new List<(int left,int right)>();
            var tails=new int[Math.Min(b-a,d-c)];
            var previous=new int[tails.Length];
            int size=0;
            for(int i=a;i<b;i++){
                if((i&1023)==0)token.ThrowIfCancellationRequested();
                var p=positions[x[i]];
                if(p.left<0||p.right<0||string.IsNullOrWhiteSpace(x[i]))continue;
                int lo=0,hi=size;
                while(lo<hi){
                    int mid=(lo+hi)/2;
                    if(pairs[tails[mid]].right<p.right)lo=mid+1;
                    else hi=mid;
                }
                previous[pairs.Count]=lo>0?tails[lo-1]:-1;
                tails[lo]=pairs.Count;
                if(lo==size)size++;
                pairs.Add(p);
            }
            var ordered=new List<(int left,int right)>(size);
            for(int i=size>0?tails[size-1]:-1;i>=0;i=previous[i])ordered.Add(pairs[i]);
            ordered.Reverse();
            return ordered;
        }

        // k is the horizontal minus vertical distance from this search's
        // starting corner. The two searches meet on complementary diagonals.
        bool Split(int a,int b,int c,int d,out int i,out int j){
            int n=b-a,m=d-c,delta=n-m,limit=(n+m+1)/2,offset=limit+1;
            i=a;j=c;
            if(work<=0)return false;
            int needed=2*limit+3;
            if(ahead==null||ahead.Length<needed){
                int capacity=Math.Max(needed,(ahead?.Length??32)*2);
                ahead=new int[capacity];behind=new int[capacity];
            }
            ahead[offset+1]=behind[offset+1]=0;
            bool odd=(delta&1)!=0;
            for(int h=0;h<=limit;h++){
                token.ThrowIfCancellationRequested();
                for(int side=0;side<2;side++){
                    bool reverse=side==1;
                    var front=reverse?behind:ahead;
                    var other=reverse?ahead:behind;
                    int otherDepth=reverse?h:h-1;
                    int low=Math.Max(-h,h-2*m),high=Math.Min(h,2*n-h);
                    for(int k=low;k<=high;k+=2){
                        if(--work<0)return false;
                        int at=offset+k;
                        int u=k==-h||k!=h&&front[at-1]<front[at+1]?front[at+1]:front[at-1]+1;
                        int v=u-k;
                        while(u<n&&v<m&&(reverse?x[b-u-1]==y[d-v-1]:x[a+u]==y[c+v])){u++;v++;}
                        front[at]=u;
                        int opposite=delta-k;
                        if(odd==reverse||opposite<Math.Max(-otherDepth,otherDepth-2*m)||
                            opposite>Math.Min(otherDepth,2*n-otherDepth)||u+other[offset+opposite]<n)continue;
                        i=reverse?b-u:a+u;j=reverse?d-v:c+v;
                        return i>=a&&i<=b&&j>=c&&j<=d;
                    }
                }
            }
            return false;
        }
    }
    static void MarkDifference(ref Line a,ref Line b){
        string x=a.Code,y=b.Code;
        int start=0,left=x.Length,right=y.Length;
        while(start<left&&start<right&&x[start]==y[start])start++;
        while(left>start&&right>start&&x[left-1]==y[right-1]){left--;right--;}
        if(start==0&&left==x.Length&&right==y.Length)return;
        if(start>0&&char.IsHighSurrogate(x[start-1]))start--;
        if(left<x.Length&&char.IsLowSurrogate(x[left])){left++;right++;}
        a.HighlightStart=b.HighlightStart=start;
        a.HighlightEnd=left;b.HighlightEnd=right;
    }
}
}
